using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using ProxyMapService.WebLogging;
using ProxyMapService.WebLogging.Dtos;
using System.Threading.Channels;

namespace ProxyMapService.Services
{
    public class WebSocketLogBackgroundService : BackgroundService
    {
        private readonly Channel<WebSocketMessageEntry> _channel;

        private readonly IHubContext<LogHub> _hubContext;
        private readonly ILogger<WebSocketLogBackgroundService> _internalLogger;
        private readonly ILogStorage _logStorage;
        private readonly IHttpTrafficStorage _httpTrafficStorage;
        private readonly IConnectionStorage _connectionStorage;
        private readonly IOptionsMonitor<WebSocketMonitoringOptions> _monitoringOptions;

        public WebSocketLogBackgroundService(
            IHubContext<LogHub> hubContext, 
            ILogger<WebSocketLogBackgroundService> internalLogger,
            ILogStorage logStorage,
            IHttpTrafficStorage httpTrafficStorage,
            IConnectionStorage connectionStorage,
            IOptionsMonitor<WebSocketMonitoringOptions> monitoringOptions)
        {
            _hubContext = hubContext;
            _internalLogger = internalLogger;
            _logStorage = logStorage;
            _httpTrafficStorage = httpTrafficStorage;
            _connectionStorage = connectionStorage;
            _monitoringOptions = monitoringOptions;

            int capacity = monitoringOptions.CurrentValue.QueueCapacity;

            _channel = Channel.CreateBounded<WebSocketMessageEntry>(new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
                SingleWriter = false
            });
        }

        public void QueueMessage(WebSocketMessageEntry entry)
        {
            _channel.Writer.TryWrite(entry);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            int maxLogEntries = _monitoringOptions.CurrentValue.EventLog.MaxEntries;
            int maxTrafficEntries = _monitoringOptions.CurrentValue.TrafficMonitor.MaxEntries;
            int maxConnectionEntries = _monitoringOptions.CurrentValue.ConnectionMonitor.MaxEntries;

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = 4,
                CancellationToken = stoppingToken
            };

            var asyncEnumerable = _channel.Reader.ReadAllAsync(stoppingToken);

            await Parallel.ForEachAsync(asyncEnumerable, parallelOptions, async (message, token) =>
            {
                try
                {
                    switch (message)
                    {
                        case LogMessageEntry log:
                            _logStorage.AddLog(log);
                            await _hubContext.Clients.All.SendAsync("EventLog", new EventLogPayload(log, maxLogEntries), token);
                            break;

                        case HttpRequestMessageEntry request:
                            _httpTrafficStorage.AddRequestEntry(request);
                            await _hubContext.Clients.All.SendAsync("HttpRequest", new HttpRequestPayload(request.Dto, maxTrafficEntries), token);
                            break;

                        case HttpResponseMessageEntry response:
                            _httpTrafficStorage.AddResponseEntry(response);
                            await _hubContext.Clients.All.SendAsync("HttpResponse", new HttpResponsePayload(response.Dto, maxTrafficEntries), token);
                            break;

                        case HttpCompletionEntry completion:
                            _httpTrafficStorage.AddCompletionEntry(completion);
                            await _hubContext.Clients.All.SendAsync("HttpCompletion", new HttpCompletionPayload(completion.Dto, maxTrafficEntries), token);
                            break;

                        case HttpRequestBodyEntry body:
                            _httpTrafficStorage.AddRequestBodyEntry(body);
                            await _hubContext.Clients.All.SendAsync("HttpRequestBody", new HttpBodyPayload(HttpBodyDto.CreateWithoutContent(body.Dto), maxTrafficEntries), token);
                            break;

                        case HttpResponseBodyEntry body:
                            _httpTrafficStorage.AddResponseBodyEntry(body);
                            await _hubContext.Clients.All.SendAsync("HttpResponseBody", new HttpBodyPayload(HttpBodyDto.CreateWithoutContent(body.Dto), maxTrafficEntries) , token);
                            break;

                        case ConnectionStartedEntry started:
                            _connectionStorage.AddEntry(started);
                            await _hubContext.Clients.All.SendAsync("ConnectionStarted", new ConnectionStartedPayload(started.Dto, maxConnectionEntries), token);
                            break;

                        case ConnectionUpdateEntry update:
                            _connectionStorage.AddEntry(update);
                            await _hubContext.Clients.All.SendAsync("ConnectionUpdate", new ConnectionUpdatePayload(update.Dto, maxConnectionEntries), token);
                            break;

                        case ConnectionEndedEntry ended:
                            _connectionStorage.AddEntry(ended);
                            await _hubContext.Clients.All.SendAsync("ConnectionEnded", new ConnectionEndedPayload(ended.Dto, maxConnectionEntries), token);
                            break;

                    }
                }
                catch (Exception ex)
                {
                    _internalLogger.LogError(ex, "Error sending log via WebSocket");
                }
            });
        }
    }
}
