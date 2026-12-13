using System;
using System.Threading.Tasks;

using apibridge.Extensions;
using apibridge.Services;

using HandStack.Web.Authorization;
using HandStack.Web.Common;

using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using Newtonsoft.Json;

using Serilog;

namespace apibridge.Areas.apibridge.Controllers
{
    [Area("apibridge")]
    [Route("[area]/api/[controller]")]
    [ApiController]
    [EnableCors]
    [TypeFilter(typeof(RequestOriginActionFilter))]
    public class ServerController(ApiServerSupervisor supervisor, ILogger logger) : BaseController
    {
        private readonly ApiServerSupervisor supervisor = supervisor;
        private readonly ILogger logger = logger;

        [HttpGet("[action]")]
        public ActionResult List()
        {
            if (HttpContext.IsAllowAuthorization() == false)
            {
                return Unauthorized();
            }

            return Json(supervisor.GetSnapshots());
        }

        [HttpGet("[action]")]
        public async Task<ActionResult> Status(string serverID)
        {
            if (HttpContext.IsAllowAuthorization() == false)
            {
                return Unauthorized();
            }

            if (BridgePathPolicy.IsValidServerID(serverID) == false)
            {
                return BadRequest("serverID 확인 필요");
            }

            var snapshot = await supervisor.RefreshAsync(serverID, HttpContext.RequestAborted);
            return snapshot == null ? NotFound($"서버 정의 '{serverID}'를 찾을 수 없습니다") : Json(snapshot);
        }

        [HttpPost("[action]")]
        public Task<ActionResult> Start(string serverID) => RunAsync("start", serverID);

        [HttpPost("[action]")]
        public Task<ActionResult> Stop(string serverID) => RunAsync("stop", serverID);

        [HttpPost("[action]")]
        public Task<ActionResult> Restart(string serverID) => RunAsync("restart", serverID);

        [HttpPost("[action]")]
        public Task<ActionResult> Drain(string serverID) => RunAsync("drain", serverID);

        [HttpPost("[action]")]
        public Task<ActionResult> Resume(string serverID) => RunAsync("resume", serverID);

        [HttpGet("[action]")]
        public ActionResult Logs(string serverID, int lines = 200, string source = "console")
        {
            if (HttpContext.IsAllowAuthorization() == false)
            {
                return Unauthorized();
            }

            if (BridgePathPolicy.IsValidServerID(serverID) == false || ApiServerRegistry.Get(serverID) == null)
            {
                return NotFound($"서버 정의 '{serverID}'를 찾을 수 없습니다");
            }

            return Json(new { ServerID = serverID, Source = source, Lines = supervisor.ReadLogLines(serverID, source, lines) });
        }

        [HttpPost("[action]")]
        public ActionResult Reload()
        {
            if (HttpContext.IsAllowAuthorization() == false)
            {
                return Unauthorized();
            }

            try
            {
                ApiServerRegistry.LoadAll(logger);
                BridgeMapper.LoadContract(logger);
                return Json(new { Servers = ApiServerRegistry.GetAll().Count, Contracts = BridgeMapper.BridgeMappings.Count });
            }
            catch (Exception exception)
            {
                logger.Error(exception, "[{LogCategory}] apibridge 다시 읽기 오류", "Server/Reload");
                return StatusCode(StatusCodes.Status500InternalServerError, "apibridge 서버 정의·계약 다시 읽기 중 오류가 발생했습니다.");
            }
        }

        private async Task<ActionResult> RunAsync(string action, string serverID)
        {
            if (HttpContext.IsAllowAuthorization() == false)
            {
                return Unauthorized();
            }

            if (BridgePathPolicy.IsValidServerID(serverID) == false)
            {
                return BadRequest("serverID 확인 필요");
            }

            var result = await supervisor.ExecuteAsync(action, serverID);
            return result.Success ? Json(result) : StatusCode(StatusCodes.Status409Conflict, result);
        }

        private ContentResult Json(object value)
        {
            return Content(JsonConvert.SerializeObject(value), "application/json");
        }
    }
}
