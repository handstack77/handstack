using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

using HandStack.Core;
using HandStack.Core.ExtensionMethod;
using HandStack.Web;
using HandStack.Web.ApiClient;
using HandStack.Web.Authorization;
using HandStack.Web.Common;
using HandStack.Web.Entity;
using HandStack.Web.Extensions;

using Mediator;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;

using Newtonsoft.Json;

using Serilog;

using Sqids;

using wwwroot.Entity;
using wwwroot.Extensions;

namespace wwwroot.Areas.wwwroot.Controllers
{
    [Area("wwwroot")]
    [Route("[area]/api/[controller]")]
    [ApiController]
    public class IndexController(IMediator mediator, ILogger logger, IDistributedCache distributedCache, ISequentialIdGenerator sequentialIdGenerator, SqidsEncoder<int> sqids, IAntiforgery antiforgery) : BaseController
    {
        private static readonly HttpClient SecretHttpClient = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(3) };
        private readonly IMediator mediator = mediator;
        private readonly ILogger logger = logger;
        private readonly IDistributedCache distributedCache = distributedCache;
        private readonly ISequentialIdGenerator sequentialIdGenerator = sequentialIdGenerator;
        private readonly SqidsEncoder<int> sqids = sqids;
        private readonly IAntiforgery antiforgery = antiforgery;

        [HttpGet]
        public string Get()
        {
            return "wwwroot IndexController";
        }

        [HttpGet("[action]")]
        public IActionResult GetAntiForgeryToken()
        {
            var tokens = antiforgery.GetAndStoreTokens(HttpContext);
            return new JsonResult(new { token = tokens.RequestToken });
        }

        [HttpGet("[action]")]
        public async Task<IActionResult> ValidateToken()
        {
            try
            {
                await antiforgery.ValidateRequestAsync(HttpContext);
                return Ok();
            }
            catch
            {
                return BadRequest();
            }
        }

        [HttpGet("[action]")]
        [HttpPost("[action]")]
        public async Task<ActionResult> CreateID(string? applicationID, string? projectID, string? transactionID, string? serviceID, string? tokenID, string? screenID, int? fromMinutes = 10)
        {
            ActionResult result = BadRequest();

            if (Request.Method == "POST")
            {
                var rawBody = await Request.GetRawBodyStringAsync();
                var rawSetting = JsonConvert.DeserializeAnonymousType(rawBody, new
                {
                    applicationID = "",
                    projectID = "",
                    transactionID = "",
                    serviceID = "",
                    screenID = "",
                    tokenID = ""
                });

                if (rawSetting != null)
                {
                    applicationID = rawSetting.applicationID;
                    projectID = rawSetting.projectID;
                    transactionID = rawSetting.transactionID;
                    serviceID = rawSetting.serviceID;
                    screenID = rawSetting.screenID;
                    tokenID = rawSetting.tokenID;
                }
            }

            if (!string.IsNullOrWhiteSpace(applicationID)
                && !string.IsNullOrWhiteSpace(projectID)
                && !string.IsNullOrWhiteSpace(transactionID)
                && !string.IsNullOrWhiteSpace(serviceID)
            )
            {
                var isWithOrigin = false;
                var requestRefererUrl = Request.Headers.Referer.ToString();
                if (!string.IsNullOrWhiteSpace(requestRefererUrl))
                {
                    for (var i = 0; i < GlobalConfiguration.WithOrigins.Count; i++)
                    {
                        var origin = GlobalConfiguration.WithOrigins[i];
                        if (requestRefererUrl.IndexOf(origin) > -1)
                        {
                            isWithOrigin = true;
                            break;
                        }
                    }
                }
                else if (GlobalConfiguration.WithOrigins.Contains(Request.GetBaseUrl()) == true)
                {
                    isWithOrigin = true;
                }

                if (isWithOrigin == false)
                {
                    result = BadRequest();
                }
                else if (IsCreateIDAllowed(string.IsNullOrWhiteSpace(screenID) ? transactionID : screenID) == false)
                {
                    logger.Warning("[{LogCategory}] CreateID 발급 권한 없음. ApplicationID: {ApplicationID}, ScreenID: {ScreenID}, RemoteIP: {RemoteIP}", "Index/CreateID", applicationID, screenID, HttpContext.Connection.RemoteIpAddress?.ToString());
                    result = Unauthorized();
                }
                else
                {
                    try
                    {
                        var transactionObject = new TransactionClientObject
                        {
                            SystemID = TransactionConfig.Transaction.SystemID,
                            ProgramID = applicationID,
                            BusinessID = projectID,
                            TransactionID = transactionID,
                            FunctionID = serviceID,
                            ScreenID = string.IsNullOrWhiteSpace(screenID) ? transactionID : screenID
                        };

                        var requestID = GetRequestID(transactionObject, tokenID);
                        if (distributedCache.Get(requestID) != null)
                        {
                            distributedCache.Remove(requestID);
                        }

                        var options = new DistributedCacheEntryOptions()
                        .SetAbsoluteExpiration(TimeSpan.FromMinutes(fromMinutes == null ? 10 : (int)fromMinutes));
                        distributedCache.Set(requestID, "".ToByte(Encoding.UTF8), options);

                        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
                        if (!string.IsNullOrWhiteSpace(tokens.RequestToken))
                        {
                            Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken,
                                new CookieOptions
                                {
                                    HttpOnly = false,
                                    Secure = false,
                                    SameSite = SameSiteMode.Strict
                                });
                        }

                        result = Ok(requestID);
                    }
                    catch (Exception exception)
                    {
                        var exceptionText = exception.ToMessage();
                        logger.Warning("[{LogCategory}] " + exceptionText, "Index/CreateID");
                        result = StatusCode(StatusCodes.Status500InternalServerError, exceptionText);
                    }
                }
            }

            return result;
        }

        private bool IsCreateIDAllowed(string? screenID)
        {
            var policy = ModuleConfiguration.CreateIDPolicy;
            if (policy.Enabled == false)
            {
                return true;
            }

            var normalizedScreenID = string.IsNullOrWhiteSpace(screenID) ? string.Empty : screenID.Trim();
            if (Contains(policy.AllowedScreens, normalizedScreenID))
            {
                return true;
            }

            if (IsServerAuthorizationKeyAllowed(policy))
            {
                return true;
            }

            return (User.Identity?.IsAuthenticated == true);
        }

        private bool IsServerAuthorizationKeyAllowed(CreateIDPolicyConfig policy)
        {
            var authorizationKey = Request.Headers["AuthorizationKey"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(authorizationKey))
            {
                return false;
            }

            var keyPolicy = policy.AuthorizationKeys.FirstOrDefault(item =>
                string.IsNullOrWhiteSpace(item.Key) == false &&
                item.Key.Equals(authorizationKey, StringComparison.Ordinal));
            if (keyPolicy == null)
            {
                return false;
            }

            var remoteIP = HttpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
            return Contains(keyPolicy.AllowedIPs, remoteIP);
        }

        private static bool Contains(IEnumerable<string>? values, string value)
        {
            return values != null && values.Any(item => item.Trim().Equals(value, StringComparison.OrdinalIgnoreCase));
        }

        private static string GetRequestID(TransactionClientObject transactionObject, string? tokenID)
        {
            string requestID;
            var installType = TransactionConfig.Program.InstallType;
            var environment = TransactionConfig.Transaction.RunningEnvironment;
            var machineTypeID = TransactionConfig.Transaction.MachineTypeID;
            var programID = transactionObject.ProgramID.PadLeft(8, '0');
            var businessID = transactionObject.BusinessID.PadLeft(3, '0');
            var transactionID = transactionObject.TransactionID.PadLeft(6, '0');
            var functionID = transactionObject.FunctionID.PadLeft(4, '0');
            tokenID = (string.IsNullOrWhiteSpace(tokenID) ? TransactionConfig.Program.ClientTokenID : tokenID).PadLeft(6, '0');
            var requestTime = DateTime.Now.ToString("HHmmss");

            requestID = $"{installType}{environment}{programID}{businessID}{transactionID}{functionID}{machineTypeID}{tokenID}{requestTime}";
            return requestID;
        }

        [HttpGet("[action]")]
        public string SHA256Hash(string text)
        {
            Reflector.AssertLicenseStaticFunc<string>(ModuleConfiguration.ModuleID, typeof(ModuleConfiguration), "MyStaticMethod", "example parameter");
            return text.ToSHA256();
        }

        [HttpGet("[action]")]
        public ActionResult ID(int? count, bool? hasSplits = false)
        {
            _ = BadRequest();
            ActionResult result;
            if (hasSplits == true)
            {
                if (count != null && count > 0)
                {
                    var list = new List<string>();
                    for (var i = 0; i < count; i++)
                    {
                        list.Add(sequentialIdGenerator.NewId().ToString());
                    }
                    result = new JsonResult(list);
                }
                else
                {
                    result = Content(sequentialIdGenerator.NewId().ToString());
                }
            }
            else
            {
                if (count != null && count > 0)
                {
                    var list = new List<string>();
                    for (var i = 0; i < count; i++)
                    {
                        list.Add(sequentialIdGenerator.NewId().ToString("N"));
                    }
                    result = new JsonResult(list);
                }
                else
                {
                    result = Content(sequentialIdGenerator.NewId().ToString("N"));
                }
            }

            return result;
        }

        [HttpGet("[action]")]
        public ActionResult GUID(bool? hasSplits = false)
        {
            if (hasSplits == true)
            {
                return Content(Guid.NewGuid().ToString());
            }
            else
            {
                return Content(Guid.NewGuid().ToString("N"));
            }
        }

        [HttpGet("[action]")]
        public ActionResult EncodeNo([FromQuery] int[] numbers, string? key)
        {
            return Content(sqids.Encode(numbers), "text/html");
        }

        [HttpGet("[action]")]
        public ActionResult DecodeNo(string hash, string? key)
        {
            return Content(string.Join(",", sqids.Decode(hash)), "text/html");
        }

        [HttpGet("[action]")]
        public async Task<ActionResult<string>> GetSecret(string? baseUrl, string keyName)
        {
            if (ModuleAuthorization.IsAllowed(HttpContext, ModuleConfiguration.AuthorizationKey, ModuleConfiguration.AllowClientIP) == false)
            {
                return BadRequest();
            }

            if (SecretServerPolicy.TryCreateRequestUri(baseUrl, keyName, GlobalConfiguration.ServerPort, ModuleConfiguration.SecretServerUrls, out var requestUri) == false)
            {
                logger.Warning("[{LogCategory}] 허용되지 않은 Secret 요청. KeyName: {KeyName}", "Index/GetSecret", keyName);
                return BadRequest();
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);

                request.Headers.Add("HandStack-MachineID", GlobalConfiguration.HardwareID);
                request.Headers.Add("HandStack-IP", GlobalConfiguration.ServerLocalIP);
                request.Headers.Add("HandStack-HostName", GlobalConfiguration.HostName);
                request.Headers.Add("HandStack-Environment", GlobalConfiguration.RunningEnvironment);

                using var response = await SecretHttpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();

                var secretData = await response.Content.ReadAsStringAsync();
                var keyItem = JsonConvert.DeserializeObject<KeyItem>(secretData);
                if (keyItem == null || string.IsNullOrWhiteSpace(keyItem.Key))
                {
                    logger.Warning("[{LogCategory}] Secret 응답 확인 필요. KeyName: {KeyName}", "Index/GetSecret", keyName);
                    return string.Empty;
                }

                var vaultKey = (ModuleConfiguration.SystemVaultKey + "|" + keyItem.Key.PadRight(32, '0')).SubstringSafe(0, 32);
                var content = keyItem.IsEncryption.ToBoolean() == true ? keyItem.Value.DecryptAES(vaultKey) : keyItem.Value;

                return content;
            }
            catch (Exception exception)
            {
                logger.Warning(exception, "[{LogCategory}] Secret 조회 오류. KeyName: {KeyName}", "Index/GetSecret", keyName);
                return string.Empty;
            }
        }
    }
}


