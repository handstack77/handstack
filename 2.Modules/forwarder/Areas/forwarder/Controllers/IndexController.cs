using HandStack.Web.Common;

using Microsoft.AspNetCore.Mvc;

namespace forwarder.Areas.forwarder.Controllers
{
    [Area("forwarder")]
    [Route("[area]/api/[controller]")]
    [ApiController]
    public class IndexController : BaseController
    {
        [HttpGet]
        public string Get()
        {
            return "forwarder 기본 컨트롤러";
        }
    }
}
