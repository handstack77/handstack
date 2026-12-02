using System;
using System.Collections.Generic;

using HandStack.Web.Common;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

using Serilog;

namespace wwwroot.Areas.wwwroot.Controllers
{
    [Area("wwwroot")]
    [Route("[controller]")]
    [ApiController]
    public class ErrorController(IConfiguration configuration, ILogger logger) : BaseController
    {
        private readonly IConfiguration configuration = configuration;
        private readonly ILogger logger = logger;

        [HttpGet]
        public IEnumerable<string> Get()
        {
            return new string[] { "value1", "value2" };
        }

        [HttpGet("test-throw-404")]
        public IActionResult Throw404() => StatusCode(StatusCodes.Status404NotFound);

        [HttpGet("test-throw-422")]
        public IActionResult Throw422() => StatusCode(StatusCodes.Status422UnprocessableEntity);

        [HttpGet("test-throw-500")]
        public IActionResult Throw500() => StatusCode(StatusCodes.Status500InternalServerError);

        [HttpGet("test-throw-exception")]
        public IActionResult ThrowException()
        {
            throw new InvalidOperationException("Test exception");
        }
    }
}
