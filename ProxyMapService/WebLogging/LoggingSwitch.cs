using ProxyMapService.Proxy.Counters;

namespace ProxyMapService.WebLogging
{
    public class LoggingSwitch : IEventLoggingSwitch, IHttpLoggingSwitch, IConnectionLoggingSwitch
    {
        public bool IsEventCapture { get; set; }
        public bool IsHttpCapture { get; set; }
        public bool IsConnectionCapture { get; set; }
    }
}
