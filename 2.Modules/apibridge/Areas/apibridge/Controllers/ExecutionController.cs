using System;
using System.Linq;
using System.Threading.Tasks;

using apibridge.Encapsulation;
using apibridge.Events;
using apibridge.Extensions;

using HandStack.Web;
using HandStack.Web.Common;
using HandStack.Web.MessageContract.Enumeration;
using HandStack.Web.MessageContract.Message;

using Mediator;

using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using Newtonsoft.Json;

namespace apibridge.Areas.apibridge.Controllers
{
    [Area("apibridge")]
    [Route("[area]/api/[controller]")]
    [ApiController]
    [EnableCors]
    public class ExecutionController(Serilog.ILogger logger, IBridgeDataClient dataClient, IMediator mediator) : BaseController
    {
        private readonly Serilog.ILogger logger = logger;
        private readonly IBridgeDataClient dataClient = dataClient;
        private readonly IMediator mediator = mediator;

        [HttpGet("[action]")]
        public ActionResult Meta()
        {
            if (HttpContext.IsAllowAuthorization() == false)
            {
                return BadRequest();
            }

            var value = BridgeMapper.BridgeMappings.Values
                .OrderBy(item => item.QueryID, StringComparer.OrdinalIgnoreCase)
                .Select(item => new { item.QueryID, item.Kind, item.ServerID, item.Method, item.Path, item.Action, item.Use, item.Description })
                .ToList();
            return Content(JsonConvert.SerializeObject(value), "application/json");
        }

        [HttpGet("[action]")]
        public async Task<ActionResult> Refresh(string changeType, string filePath)
        {
            if (HttpContext.IsAllowAuthorization() == false)
            {
                return BadRequest();
            }

            try
            {
                var actionResult = await mediator.Send(new ApiBridgeRefreshRequest(changeType, filePath));
                return Content(JsonConvert.SerializeObject(actionResult), "application/json");
            }
            catch (Exception exception)
            {
                logger.Error(exception, "[{LogCategory}] apibridge 계약 리프레시 오류", "Execution/Refresh");
                return StatusCode(StatusCodes.Status500InternalServerError, "apibridge 계약 리프레시 중 오류가 발생했습니다.");
            }
        }

        [HttpPost]
        public async Task<ActionResult> Execute(DynamicRequest request)
        {
            var response = new DynamicResponse
            {
                Acknowledge = AcknowledgeType.Failure
            };

            if (request == null)
            {
                response.ExceptionText = "빈 요청. 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(response), "application/json");
            }

            if (HttpContext.IsAllowAuthorization() == false)
            {
                response.ExceptionText = "필수 접근 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(response), "application/json");
            }

            if (string.IsNullOrWhiteSpace(request.RequestID))
            {
                request.RequestID = $"SELF_{GlobalConfiguration.SystemID}{GlobalConfiguration.HostName}{GlobalConfiguration.RunningEnvironment}{DateTime.Now:yyyyMMddHHmmssfff}";
            }

            if (string.IsNullOrWhiteSpace(request.GlobalID))
            {
                request.GlobalID = request.RequestID;
            }

            response.CorrelationID = request.GlobalID;
            try
            {
                await dataClient.ExecuteDynamicBridgeMap(request, response, HttpContext.RequestAborted);
                if (string.IsNullOrWhiteSpace(response.ExceptionText) == false)
                {
                    logger.Warning("[{LogCategory}] [{GlobalID}] {ExceptionText}", "Execution/Execute", request.GlobalID, response.ExceptionText);
                }
            }
            catch (Exception exception)
            {
                response.Acknowledge = AcknowledgeType.Failure;
                response.ExceptionText = "apibridge 실행 중 오류가 발생했습니다.";
                logger.Error(exception, "[{LogCategory}] [{GlobalID}] apibridge 실행 오류", "Execution/Execute", request.GlobalID);
            }

            return Content(JsonConvert.SerializeObject(response), "application/json");
        }
    }
}
