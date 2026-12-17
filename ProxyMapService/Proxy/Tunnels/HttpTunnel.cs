using ProxyMapService.Proxy.Cache;
using ProxyMapService.Proxy.Counters;
using ProxyMapService.Proxy.Handlers;
using ProxyMapService.Proxy.Http;
using ProxyMapService.Proxy.Proto;
using ProxyMapService.Proxy.Sessions;
using System.Text;
using HttpRequestHeader = ProxyMapService.Proxy.Headers.HttpRequestHeader;

namespace ProxyMapService.Proxy.Tunnels
{
    public abstract partial class HttpTunnel : IDisposable
    {
        protected readonly SessionContext _context;
        protected readonly ITunnelStream _source;
        protected readonly ITunnelStream _destination;
        protected readonly TaskCompletionSource _destinationReady;
        protected readonly BytesReadCounter _readCounter;
        protected readonly BytesSendCounter _sendCounter;
        protected readonly TunnelState _selfState;
        protected readonly TunnelState _otherTunnelState;

        protected const int BufferSize = 8192;

        public HttpTunnel(
            SessionContext context,
            ITunnelStream source,
            ITunnelStream destination,
            TaskCompletionSource destinationReady,
            BytesReadCounter readCounter,
            BytesSendCounter sendCounter,
            TunnelState selfState,
            TunnelState otherTunnelState)
        {
            _context = context;
            _source = source;
            _destination = destination;
            _destinationReady = destinationReady;
            _readCounter = readCounter;
            _sendCounter = sendCounter;
            _selfState = selfState;
            _otherTunnelState = otherTunnelState;
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
        }

        public async Task RunAsync()
        {
            var buffer = new byte[BufferSize];

            var token = _context.TunnelCt;

            try
            {
                int bytesRead;
                do
                {
                    if (_readCounter.IsLogReading)
                    {
                        LogTunnelReading(
                            _context.Logger,
                            _selfState.TunnelId,
                            StreamDirectionName.GetName(_readCounter.Direction));
                    }
                    try
                    {
                        bytesRead = await _source.ReadAsync(buffer.AsMemory(0, BufferSize), token);
                    }
                    catch (IOException ex)
                    {
                        if (_readCounter.IsLogReading)
                        {
                            LogTunnelDebugError(_context.Logger, ex.GetType().Name, ex.Message);
                        }
                        _source.OnDisconnected();
                        break;
                    }
                    if (bytesRead > 0)
                    {
                        await ProcessAsync(buffer.AsMemory(0, bytesRead), token);
                    }
                } while (bytesRead > 0 && !token.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (_context.TunnelCt.IsCancellationRequested)
            {
                // Normal tunnel shutdown.
            }
            catch (ObjectDisposedException ex)
            {
                if (_readCounter.IsLogReading)
                {
                    LogTunnelDebugError(_context.Logger, ex.GetType().Name, ex.Message);
                }
            }
            catch (IOException ex)
            {
                if (_readCounter.IsLogReading)
                {
                    LogTunnelDebugError(_context.Logger, ex.GetType().Name, ex.Message);
                }
            }
            catch (TimeoutException ex)
            {
                // Expected failure mode of the outgoing stream (e.g. the WireGuard TCP fatal). Already logged by the
                // tunnel handler as [RequestTunnel]/[ResponseTunnel] without a stack trace; do not duplicate it as a
                // multi-line [Tunnel] error here.
                if (_readCounter.IsLogReading)
                {
                    LogTunnelDebugError(_context.Logger, ex.GetType().Name, ex.Message);
                }
            }
            catch (Exception ex)
            {
                LogTunnelError(_context.Logger, ex.GetType().Name, ex.Message);
            }
        }

        protected abstract Task ProcessAsync(ReadOnlyMemory<byte> data, CancellationToken ct);

        #region High-Performance Logging

        [LoggerMessage(
            EventId = 1401,
            Level = LogLevel.Error,
            Message = "[Tunnel] {ExceptionName}: {ErrorMessage}")]
        protected static partial void LogTunnelError(ILogger logger, string exceptionName, string errorMessage);

        [LoggerMessage(
            EventId = 1402,
            Level = LogLevel.Debug,
            Message = "Tunnel {tunnelId}: reading from {direction}...")]
        protected static partial void LogTunnelReading(ILogger logger, long tunnelId, string direction);

        [LoggerMessage(
            EventId = 1403,
            Level = LogLevel.Debug,
            Message = "Tunnel {tunnelId}: Reset reading headers")]
        protected static partial void LogTunnelResetReadingHeaders(ILogger logger, long tunnelId);

        [LoggerMessage(
            EventId = 1404,
            Level = LogLevel.Debug,
            Message = "Tunnel {tunnelId}: Resetting other tunnel ({otherTunnelId}) reading headers")]
        protected static partial void LogOtherTunnelResetReadingHeaders(ILogger logger, long tunnelId, long otherTunnelId);

        [LoggerMessage(
            EventId = 1405,
            Level = LogLevel.Debug,
            Message = "Tunnel {tunnelId}: Reading headers from {direction}...")]
        protected static partial void LogTunnelReadingHeaders(ILogger logger, long tunnelId, string direction);

        [LoggerMessage(
            EventId = 1406,
            Level = LogLevel.Debug,
            Message = "Tunnel {tunnelId}: Headers read from {direction}")]
        protected static partial void LogTunnelHeadersRead(ILogger logger, long tunnelId, string direction);

        [LoggerMessage(
            EventId = 1407,
            Level = LogLevel.Debug,
            Message = "[Tunnel] {ExceptionName}: {ErrorMessage}")]
        protected static partial void LogTunnelDebugError(ILogger logger, string exceptionName, string errorMessage);

        [LoggerMessage(
            EventId = 1408,
            Level = LogLevel.Debug,
            Message = "Tunnel {tunnelId}: Body read from {direction}")]
        protected static partial void LogTunnelBodyRead(ILogger logger, long tunnelId, string direction);

        [LoggerMessage(
            EventId = 1409,
            Level = LogLevel.Debug,
            Message = "Tunnel {tunnelId}: sending to {direction}...")]
        protected static partial void LogTunnelSending(ILogger logger, long tunnelId, string direction);

        #endregion

        protected static async Task ReplyCacheFile(CacheEntry cacheEntry, FileStream cacheFileStream, ITunnelStream incomingStream, 
            SessionContext context, HttpRequestHeader? requestHeader)
        {
            context.ProxyCounters.SessionsCounter?.OnCacheResponse(context);
            await HttpProto.HttpReplyCacheFileStream(context, requestHeader, (Stream)incomingStream, cacheEntry, cacheFileStream);
            context.Logger.LogResponseFromCache(cacheFileStream.Name);
        }

        protected virtual async Task SendHeaderAsync(string[] lines, IHttpBodyTracker tracker, CancellationToken ct)
        {
            string header = string.Join("\r\n", lines);
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            await SendRawAsync(headerBytes.AsMemory(0, headerBytes.Length), ct);
        }

        protected virtual async Task SendBodyAsync(ReadOnlyMemory<byte> bytes, IHttpBodyTracker tracker, CancellationToken ct)
        {
            await SendRawAsync(bytes, ct);
        }

        protected virtual async Task SendRawAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct)
        {
            if (_sendCounter.IsLogSending)
            {
                LogTunnelSending(
                    _context.Logger,
                    _selfState.TunnelId,
                    StreamDirectionName.GetName(_sendCounter.Direction));
            }
            await _destinationReady.Task.WaitAsync(ct);
            await _destination.WriteAsync(bytes, ct);
        }
    }
}
