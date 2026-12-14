using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace HandStack.Web.Extensions
{
    public static class HttpRequestExtensions
    {
        public static async Task<string> GetRawBodyStringAsync(this HttpRequest request, Encoding? encoding = null, Stream? inputStream = null)
        {
            encoding ??= Encoding.UTF8;

            request.EnableBuffering();
            inputStream ??= (request ?? throw new ArgumentNullException(nameof(request))).Body;

            if (inputStream.CanSeek == true)
            {
                inputStream.Position = 0;
            }

            using var reader = new StreamReader(inputStream, encoding, detectEncodingFromByteOrderMarks: false, bufferSize: -1, leaveOpen: true);
            var body = await reader.ReadToEndAsync();

            if (inputStream.CanSeek == true)
            {
                inputStream.Position = 0;
            }

            return body;
        }

        public static async Task<byte[]> GetRawBodyBytesAsync(this HttpRequest request, Stream? inputStream = null)
        {
            request.EnableBuffering();
            inputStream ??= (request ?? throw new ArgumentNullException(nameof(request))).Body;

            if (inputStream.CanSeek == true)
            {
                inputStream.Position = 0;
            }

            using var ms = new MemoryStream();
            await inputStream.CopyToAsync(ms);

            if (inputStream.CanSeek == true)
            {
                inputStream.Position = 0;
            }

            return ms.ToArray();
        }

        public static string GetBaseUrl(this HttpRequest request)
        {
            var protocol = request.GetHeaderValueAs<string>("X-Forwarded-Proto");
            if (!string.IsNullOrWhiteSpace(protocol))
            {
                request.Scheme = protocol;
            }

            return $"{request.Scheme}://{request.Host}";
        }

        public static string GetUrlAuthority(this HttpRequest request)
        {
            var protocol = request.GetHeaderValueAs<string>("X-Forwarded-Proto");
            if (!string.IsNullOrWhiteSpace(protocol))
            {
                request.Scheme = protocol;
            }

            return $"{request.Scheme}://{request.Host}{request.Path}";
        }

        public static string GetAbsoluteUrl(this HttpRequest request)
        {
            var protocol = request.GetHeaderValueAs<string>("X-Forwarded-Proto");
            if (!string.IsNullOrWhiteSpace(protocol))
            {
                request.Scheme = protocol;
            }

            return $"{request.Scheme}://{request.Host}{request.PathBase}{request.Path}{request.QueryString}";
        }

        public static int GetInt(this string value)
        {
            if (int.TryParse(value, out var result) == true)
            {
                return result;
            }
            else
            {
                return 0;
            }
        }

        public static long GetLong(this string value)
        {
            if (long.TryParse(value, out var result) == true)
            {
                return result;
            }
            else
            {
                return 0;
            }
        }

        public static int GetOffsetMinutes(this HttpRequest request, string offsetKey = "OffsetMinutes")
        {
            var result = DateTimeOffset.Now.TotalOffsetMinutes;
            var offsetMinutes = GetContainValue(request, "OffsetMinutes");
            _ = string.IsNullOrWhiteSpace(offsetMinutes) ? result : offsetMinutes.ParseInt(result);

            return result;
        }

        public static string GetQueryValue(this HttpRequest request, string requestKey, string defaultValue = "")
        {
            var result = "";
            ArgumentNullException.ThrowIfNull(request);
            if (request.Query.ContainsKey(requestKey) == true)
            {
                result = request.Query[requestKey].ToString();
            }

            if (string.IsNullOrWhiteSpace(result) && !string.IsNullOrWhiteSpace(defaultValue))
            {
                result = defaultValue;
            }

            return result;
        }

        public static string GetFormValue(this HttpRequest request, string requestKey, string defaultValue = "")
        {
            var result = "";
            ArgumentNullException.ThrowIfNull(request);
            if (request.HasFormContentType == true && request.Form.ContainsKey(requestKey) == true)
            {
                result = request.Form[requestKey].ToString();
            }

            if (string.IsNullOrWhiteSpace(result) && !string.IsNullOrWhiteSpace(defaultValue))
            {
                result = defaultValue;
            }

            return result;
        }

        public static string GetRouteValue(this HttpRequest request, string requestKey, string defaultValue = "")
        {
            var result = "";
            ArgumentNullException.ThrowIfNull(request);
            if (request.RouteValues.ContainsKey(requestKey) == true)
            {
                result = (request.RouteValues[requestKey]?.ToString()).ToStringSafe();
            }

            if (string.IsNullOrWhiteSpace(result) && !string.IsNullOrWhiteSpace(defaultValue))
            {
                result = defaultValue;
            }

            return result;
        }

        public static string GetHeaderValue(this HttpRequest request, string requestKey, string defaultValue = "")
        {
            var result = "";
            ArgumentNullException.ThrowIfNull(request);
            if (request.Headers.ContainsKey(requestKey) == true)
            {
                result = request.Headers[requestKey].ToString();
            }

            if (string.IsNullOrWhiteSpace(result) && !string.IsNullOrWhiteSpace(defaultValue))
            {
                result = defaultValue;
            }

            return result;
        }

        public static string GetContainValue(this HttpRequest request, string requestKey, string defaultValue = "")
        {
            var result = "";
            ArgumentNullException.ThrowIfNull(request);
            if (request.Query.ContainsKey(requestKey) == true)
            {
                result = request.Query[requestKey].ToString();
            }
            else if (request.HasFormContentType == true && request.Form.ContainsKey(requestKey) == true)
            {
                result = request.Form[requestKey].ToString();
            }
            else if (request.RouteValues.ContainsKey(requestKey) == true)
            {
                result = (request.RouteValues[requestKey]?.ToString()).ToStringSafe();
            }
            else if (request.Headers.ContainsKey(requestKey) == true)
            {
                result = request.Headers[requestKey].ToString();
            }

            if (string.IsNullOrWhiteSpace(result) && !string.IsNullOrWhiteSpace(defaultValue))
            {
                result = defaultValue;
            }

            return result;
        }

        public static ControllerActionDescriptor? GetControllerByUrl(this HttpContext httpContext)
        {
            ControllerActionDescriptor? result = null;

            ArgumentNullException.ThrowIfNull(httpContext);
            var isApiPath = httpContext.Request.Path.ToString().Contains("/api/");
            var areaName = httpContext.Request.RouteValues["area"].ToStringSafe();
            var controllerName = httpContext.Request.RouteValues["controller"].ToStringSafe();
            var actionName = httpContext.Request.RouteValues["action"].ToStringSafe();

            if (isApiPath == false || areaName == null || controllerName == null || actionName == null)
            {
            }
            else
            {
                var actionDescriptorsProvider = httpContext.RequestServices.GetRequiredService<IActionDescriptorCollectionProvider>();
                result = actionDescriptorsProvider.ActionDescriptors.Items
                .Where(s => s is ControllerActionDescriptor bb
                            && bb.ControllerTypeInfo.Assembly.GetName().Name == areaName
                            && bb.ControllerName == controllerName
                            && bb.ActionName == actionName
                            && (bb.ActionConstraints == null
                                || (bb.ActionConstraints != null
                                    && bb.ActionConstraints.Any(x => x is HttpMethodActionConstraint cc
                                    && cc.HttpMethods.Any(m => m.Equals(httpContext.Request.Method, StringComparison.CurrentCultureIgnoreCase))))))
                .Select(s => s as ControllerActionDescriptor)
                .FirstOrDefault();
            }

            return result;
        }

        public static string ToClientAddress(this IPAddress ipAddress)
        {
            ArgumentNullException.ThrowIfNull(ipAddress);

            return ipAddress.IsIPv4MappedToIPv6 == true ? ipAddress.MapToIPv4().ToString() : ipAddress.ToString();
        }

        public static string? GetRemoteIpAddress(this HttpContext httpContext, bool tryUseXForwardHeader = true)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            var ip = httpContext.Connection.RemoteIpAddress?.ToClientAddress();

            if (ip == "::1" || ip == "0.0.0.1" || ip == "127.0.0.1" || (string.IsNullOrWhiteSpace(ip) && httpContext?.Connection?.LocalIpAddress != null))
            {
                ip = httpContext?.Connection.LocalIpAddress?.ToClientAddress();
                if (ip == "::1" || ip == "0.0.0.1" || ip == "127.0.0.1")
                {
                    var host = Dns.GetHostEntry(Dns.GetHostName());
                    foreach (var ipAddress in host.AddressList)
                    {
                        if (ipAddress.AddressFamily == AddressFamily.InterNetwork)
                        {
                            ip = ipAddress.ToString();
                            break;
                        }
                    }
                }
            }

            return ip;
        }

        public static string? GetRemoteIpAddress(this HttpContext httpContext, string reportedClientIP, string trustedProxyIP, bool tryUseXForwardHeader = true)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            var ip = httpContext.Connection.RemoteIpAddress?.ToClientAddress();

            if (string.IsNullOrWhiteSpace(ip) == false && ip == trustedProxyIP)
            {
                return reportedClientIP;
            }

            if (ip == "::1" || ip == "0.0.0.1" || ip == "127.0.0.1")
            {
                ip = reportedClientIP;
            }

            return ip;
        }

        public static T? GetHeaderValueAs<T>(this HttpRequest request, string headerName)
        {
            StringValues values = "";
            try
            {
                if (request?.Headers?.TryGetValue(headerName, out values) ?? false)
                {
                    var rawValues = values.ToString();

                    if (rawValues.IsNullOrWhitespace() == false)
                    {
                        return (T)Convert.ChangeType(values.ToString(), typeof(T));
                    }
                }
            }
            catch (Exception exception)
            {
                Console.WriteLine("[HttpRequestExtensions/GetHeaderValueAs] " + $"오류: {exception.Message}");
            }
            return default;
        }
    }
}


