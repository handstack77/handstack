using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using apibridge.Entity;
using apibridge.Extensions;
using apibridge.Services;

using HandStack.Web.Common;

using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace apibridge.Areas.apibridge.Controllers
{
    [Area("apibridge")]
    [Route("[area]/api/[controller]")]
    [ApiController]
    [EnableCors]
    public class RelayController(IHttpClientFactory httpClientFactory, ApiServerSupervisor supervisor, Serilog.ILogger logger) : BaseController
    {
        private const string RelayRouteSegment = "/api/relay/";

        private readonly IHttpClientFactory httpClientFactory = httpClientFactory;
        private readonly ApiServerSupervisor supervisor = supervisor;
        private readonly Serilog.ILogger logger = logger;

        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS", Route = "{serverID}/{**path}")]
        public async Task<IActionResult> Forward(string serverID, string? path)
        {
            if (HttpContext.IsAllowAuthorization() == false)
            {
                return RelayError(StatusCodes.Status401Unauthorized, "필수 접근 정보 확인 필요");
            }

            if (BridgePathPolicy.IsValidServerID(serverID) == false)
            {
                return RelayError(StatusCodes.Status400BadRequest, "serverID 확인 필요");
            }

            var definition = ApiServerRegistry.Get(serverID);
            if (definition == null)
            {
                return RelayError(StatusCodes.Status404NotFound, $"서버 정의 '{serverID}'를 찾을 수 없습니다");
            }

            var relayPath = ResolveRawRelayPath(serverID, path);
            if (BridgePathPolicy.IsAllowedRelayPath(definition, relayPath, out var normalizedPath, out var pathError) == false)
            {
                return RelayError(StatusCodes.Status403Forbidden, pathError);
            }

            if (supervisor.IsAcceptingTraffic(definition, out var reason) == false)
            {
                return RelayError(StatusCodes.Status503ServiceUnavailable, reason);
            }

            var globalID = "RELAY_" + Guid.NewGuid().ToString("N");
            var method = new HttpMethod(Request.Method);
            var queryString = Request.QueryString.HasValue ? Request.QueryString.Value! : "";
            using var relayRequest = new HttpRequestMessage(method, BridgePathPolicy.CombineUrl(definition.ResolvedBaseUrl, normalizedPath, queryString));
            if (HasRequestBody(method))
            {
                if (Request.Body.CanSeek)
                {
                    Request.Body.Position = 0;
                }

                relayRequest.Content = new StreamContent(Request.Body);
                if (Request.ContentLength > 0)
                {
                    relayRequest.Content.Headers.ContentLength = Request.ContentLength;
                }
            }

            foreach (var header in Request.Headers)
            {
                if (BridgePathPolicy.IsBlockedRequestHeader(header.Key))
                {
                    continue;
                }

                var values = header.Value.Where(item => item != null).Select(item => item!).ToArray();
                if (relayRequest.Headers.TryAddWithoutValidation(header.Key, values) == false && relayRequest.Content != null)
                {
                    relayRequest.Content.Headers.TryAddWithoutValidation(header.Key, values);
                }
            }

            relayRequest.Headers.TryAddWithoutValidation(BridgePathPolicy.GlobalIDHeaderName, globalID);
            var remoteIpAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
            if (string.IsNullOrWhiteSpace(remoteIpAddress) == false)
            {
                relayRequest.Headers.TryAddWithoutValidation("X-Forwarded-For", remoteIpAddress);
            }

            var timeout = definition.RequestTimeoutSeconds > 0 ? definition.RequestTimeoutSeconds : ModuleConfiguration.DefaultRequestTimeoutSeconds;
            timeout = Math.Min(timeout <= 0 ? 30 : timeout, Math.Max(1, ModuleConfiguration.MaxRequestTimeoutSeconds));
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
            timeoutSource.CancelAfter(TimeSpan.FromSeconds(timeout));

            HttpResponseMessage relayResponse;
            try
            {
                relayResponse = await httpClientFactory.CreateClient(ModuleConfiguration.ModuleID).SendAsync(relayRequest, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token);
            }
            catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested == false)
            {
                return RelayError(StatusCodes.Status504GatewayTimeout, $"{serverID} 응답 시간 초과({timeout}초)");
            }
            catch (HttpRequestException exception)
            {
                logger.Warning("[{LogCategory}] [{GlobalID}] {ServerID} 중개 연결 오류: {Message}", "Relay/Forward", globalID, serverID, exception.Message);
                return RelayError(StatusCodes.Status502BadGateway, $"{serverID} 연결 오류");
            }

            using (relayResponse)
            {
                Response.StatusCode = (int)relayResponse.StatusCode;
                foreach (var header in relayResponse.Headers.Concat(relayResponse.Content.Headers))
                {
                    if (BridgePathPolicy.IsBlockedResponseHeader(header.Key))
                    {
                        continue;
                    }

                    Response.Headers[header.Key] = header.Value.ToArray();
                }

                Response.Headers[BridgePathPolicy.GlobalIDHeaderName] = globalID;
                if (method != HttpMethod.Head)
                {
                    try
                    {
                        await using var stream = await relayResponse.Content.ReadAsStreamAsync(timeoutSource.Token);
                        await stream.CopyToAsync(Response.Body, timeoutSource.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        logger.Warning("[{LogCategory}] [{GlobalID}] {ServerID} 응답 전달 중단", "Relay/Forward", globalID, serverID);
                    }
                }
            }

            return new EmptyResult();
        }

        private string ResolveRawRelayPath(string serverID, string? path)
        {
            var rawTarget = HttpContext.Features.Get<IHttpRequestFeature>()?.RawTarget ?? "";
            var queryIndex = rawTarget.IndexOf('?');
            var rawPath = queryIndex >= 0 ? rawTarget[..queryIndex] : rawTarget;
            var marker = RelayRouteSegment + serverID;
            var markerIndex = rawPath.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (markerIndex >= 0)
            {
                var remainder = rawPath[(markerIndex + marker.Length)..];
                if (remainder.Length == 0 || remainder.StartsWith('/'))
                {
                    return remainder.Length == 0 ? "/" : remainder;
                }
            }

            return "/" + (path ?? "");
        }

        private bool HasRequestBody(HttpMethod method)
        {
            if (method == HttpMethod.Get || method == HttpMethod.Head || method == HttpMethod.Options)
            {
                return false;
            }

            return Request.ContentLength > 0 || Request.Headers.TransferEncoding.Count > 0;
        }

        private ObjectResult RelayError(int statusCode, string message)
        {
            return StatusCode(statusCode, new { error = message });
        }
    }
}
