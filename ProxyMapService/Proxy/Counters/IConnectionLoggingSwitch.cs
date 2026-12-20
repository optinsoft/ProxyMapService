namespace ProxyMapService.Proxy.Counters
{
    public interface IConnectionLoggingSwitch
    {
        bool IsConnectionCapture { get; set; }
    }
}
