using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using ProxyMapService.Proxy.Counters;
using ProxyMapService.Requests;
using ProxyMapService.Responses;
using ProxyMapService.WebLogging;
using ProxyMapService.WebLogging.Dtos;

namespace ProxyMapService.Controllers
{
    [Authorize]
    [Route("[controller]")]
    [ApiController]
    public class ConnectionsController(IConnectionStorage connectionStorage, IConnectionLoggingSwitch connectionLoggingSwitch) : ControllerBase
    {
        [HttpGet("recent")]
        public ActionResult<ConnectionHistoryDto> GetRecent()
        {
            var history = connectionStorage.GetRecentEntries();
            return Ok(history);
        }

        [HttpPost("clear")]
        public ActionResult<SuccessResponse> Clear()
        {
            connectionStorage.Clear();
            return Ok(new SuccessResponse
            {
                success = true,
                message = "The connection history has been cleared."
            });
        }

        [HttpGet("status")]
        public ActionResult<CaptureStatusResponse> GetStatus()
        {
            return Ok(new CaptureStatusResponse
            {
                capture = connectionLoggingSwitch.IsConnectionCapture
            });
        }

        [HttpPost("toggle")]
        public ActionResult<SuccessResponse> ToggleLogging([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ToggleCaptureRequest? request)
        {
            if (request == null)
            {
                return BadRequest(new
                {
                    success = false,
                    message = "Request body is required."
                });
            }
            connectionLoggingSwitch.IsConnectionCapture = request.capture;
            return Ok(new SuccessResponse
            {
                success = true,
                message = $"Connection logging status changed to: {connectionLoggingSwitch.IsConnectionCapture}"
            });
        }
    }
}
