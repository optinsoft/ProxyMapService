using ProxyMapService.Proxy.Counters;
using ProxyMapService.Proxy.Sessions;
using ProxyMapService.Proxy.Ws;
using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace ProxyMapService.Proxy.Handlers
{
    public partial class SessionWebSocketHandler : IHandler
    {
        private static readonly SessionWebSocketHandler Self = new();
        private const int BufferSize = 8192;
        private const int MaxMessageSize = 64 * 1024;

        public async Task<HandleStep> Run(SessionContext context)
        {
            if (context.IncomingStream != null && !context.Ct.IsCancellationRequested)
            {
                await ProcessWsSession(context, context.IncomingStream);
            }

            return HandleStep.Terminate;
        }

        private static async Task ProcessWsSession(SessionContext context, CountingStream incomingStream)
        {
            using WebSocket webSocket = WebSocket.CreateFromStream(
                incomingStream,
                isServer: true,
                subProtocol: null,
                keepAliveInterval: TimeSpan.FromSeconds(30)
            );

            WsConnection conn = new(webSocket);

            string sessionId = !string.IsNullOrEmpty(context.SessionId) 
                ? context.SessionId 
                : $":{context.InboundEndpoint.Port}"; // : Guid.NewGuid().ToString();

            CancellationToken ct = context.Ct;

            try
            {
                while (webSocket.State == WebSocketState.Open)
                {
                    (WebSocketMessageType type, string? text) msg;
                    try
                    {
                        msg = await ReceiveMessageAsync(webSocket, ct);
                    }
                    catch (InvalidDataException)
                    {
                        await webSocket.CloseAsync(WebSocketCloseStatus.MessageTooBig, "Message too large", ct);
                        break;
                    }

                    if (msg.type == WebSocketMessageType.Close)
                    {
                        await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Goodbye", ct);
                        break;
                    }

                    if (msg.text == null) 
                    {
                        await webSocket.CloseAsync(WebSocketCloseStatus.InvalidMessageType, "Text only", ct);
                        break;
                    }

                    try
                    {
                        using var doc = JsonDocument.Parse(msg.text);
                        var root = doc.RootElement;

                        if (root.ValueKind != JsonValueKind.Object ||
                            !root.TryGetProperty("action", out var actionEl) ||
                            actionEl.ValueKind != JsonValueKind.String)
                        {
                            await SendJsonAsync(conn, new { error = "missing_action" }, ct);
                            continue;
                        }

                        switch (actionEl.GetString())
                        {
                            case "subscribe":
                                string pattern = root.TryGetProperty("pattern", out var p) && p.ValueKind == JsonValueKind.String
                                    ? p.GetString()! : ".*";
                                var newSubId = context.SessionManager.AddUrlSubscription(conn, sessionId, pattern);
                                if (newSubId == null)
                                {
                                    await SendJsonAsync(conn, new { error = "too_many_subscriptions" }, ct);
                                }
                                else
                                {
                                    await SendJsonAsync(conn, new { status = "subscribed", session_id = sessionId, sub_id = newSubId }, ct);
                                }
                                break;
                            case "unsubscribe":
                                if(!root.TryGetProperty("sub_id", out var s) || s.ValueKind != JsonValueKind.String)
                                {
                                    await SendJsonAsync(conn, new { error = "missing_sub_id" }, ct);
                                    break;
                                }
                                string subId = s.GetString()!;
                                if (context.SessionManager.RemoveUrlSubscription(conn, subId)) 
                                {
                                    await SendJsonAsync(conn, new { status = "unsubscribed", sub_id = subId }, ct);
                                }
                                else
                                {
                                    await SendJsonAsync(conn, new { error = "unknown_sub_id", sub_id = subId }, ct);
                                }
                                break;
                            default:
                                await SendJsonAsync(conn, new { error = "unknown_action" }, ct);
                                break;
                        }
                    }
                    catch(JsonException)
                    {
                        await SendJsonAsync(conn, new { error = "invalid_json" }, ct);
                    }
                    catch (ArgumentException) // RegexParseException inherits from ArgumentException
                    {
                        await SendJsonAsync(conn, new { error = "invalid_pattern" }, ct);
                    }
                    catch (OperationCanceledException) { 
                        throw; // don't send error to the cancelled socket
                    }
                    catch (Exception)
                    {
                        await SendJsonAsync(conn, new { error = "internal_error" }, ct);
                    }
                }
            }
            catch (WebSocketException ex) when (ex.WebSocketErrorCode == WebSocketError.ConnectionClosedPrematurely)
            {
                context.Logger.LogWebSocketClosedPrematurely(sessionId);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                context.Logger.LogWebSocketCancelled(sessionId);
            }
            finally
            {
                context.SessionManager.RemoveConnectionSubscriptions(conn);
            }
        }

        public static SessionWebSocketHandler Instance()
        {
            return Self;
        }

        private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

        private static Task SendJsonAsync(WsConnection wsConnection, object payload, CancellationToken ct)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
            return wsConnection.SendTextAsync(bytes, ct);
        }

        private static async Task<(WebSocketMessageType Type, string? Text)> ReceiveMessageAsync(
            WebSocket ws, CancellationToken ct)
        {
            byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                using var ms = new MemoryStream();
                ValueWebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buffer.AsMemory(), ct);
                    if (r.MessageType == WebSocketMessageType.Close)
                        return (WebSocketMessageType.Close, null);

                    ms.Write(buffer, 0, r.Count);
                    if (ms.Length > MaxMessageSize)
                        throw new InvalidDataException("Message too large");
                }
                while (!r.EndOfMessage);

                string? text = r.MessageType == WebSocketMessageType.Text
                    ? Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length)
                    : null;
                return (r.MessageType, text);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }
}
