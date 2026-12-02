using System;
using System.Net;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.Common;
using HandStack.Web.Extensions;

using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;

using transact.Extensions;

namespace transact.Areas.transact.Controllers
{
    [Area("transact")]
    [Route("[area]/api/[controller]")]
    [ApiController]
    [EnableCors]
    public class Base64Controller(Serilog.ILogger logger, TransactLoggerClient loggerClient) : BaseController
    {
        private TransactLoggerClient loggerClient { get; } = loggerClient;
        private Serilog.ILogger logger { get; } = logger;

        [HttpGet("[action]")]
        public string Encode(string value)
        {
            string? result;
            try
            {
                value = WebUtility.UrlDecode(value);
                result = value.EncodeBase64();
            }
            catch (Exception exception)
            {
                result = "인코딩 값 확인 필요";
                logger.Warning(exception, "[{LogCategory}] Base64 인코딩 오류", "Base64/Encode");
            }

            return result;
        }

        [HttpGet("[action]")]
        public string Decode(string value)
        {
            string? result;
            try
            {
                result = value.DecodeBase64();
            }
            catch (Exception exception)
            {
                result = "Base64 문자열 확인 필요";
                logger.Warning(exception, "[{LogCategory}] Base64 디코딩 오류", "Base64/Decode");
            }

            return result;
        }
    }
}
