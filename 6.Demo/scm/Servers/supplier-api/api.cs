#:sdk Microsoft.NET.Sdk.Web
#:property TargetFramework=net10.0
#:property PublishAot=false
#:property Version=1.0.0

using System.Collections.Concurrent;
using System.Net;

using SupplierApi;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.PropertyNamingPolicy = null);

var app = builder.Build();
var shipments = new ConcurrentDictionary<string, Shipment>();
var startedAt = DateTimeOffset.UtcNow;
var ready = true;

var capacities = new Capacity[]
{
    new("V001", "미래반도체", 1200, "정상 가동"),
    new("V002", "동방케이스", 800, "정상 가동"),
    new("V003", "성우전지", 300, "설비 점검으로 생산량 감소"),
    new("X001", "세방반도체", 600, "정상 가동"),
    new("X002", "가람정밀", 500, "정상 가동")
};

app.MapGet("/health/live", () => Results.Ok());
app.MapGet("/health/ready", () => ready ? Results.Ok() : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));

var admin = app.MapGroup("/admin");
admin.AddEndpointFilter(async (context, next) =>
    context.HttpContext.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address) ? await next(context) : Results.Unauthorized());
admin.MapGet("/status", () => new
{
    status = ready ? "running" : "draining",
    ready,
    pid = Environment.ProcessId,
    startedAt,
    uptimeSeconds = (long)(DateTimeOffset.UtcNow - startedAt).TotalSeconds
});
admin.MapPost("/drain", () => { ready = false; return new { status = "draining" }; });
admin.MapPost("/resume", () => { ready = true; return new { status = "running" }; });
admin.MapPost("/stop", (IHostApplicationLifetime lifetime) =>
{
    lifetime.StopApplication();
    return Results.Accepted(value: new { status = "stopping" });
});

app.MapGet("/api/capacity", () => capacities);

app.MapGet("/api/shipments", (string? site) => shipments.Values
    .Where(shipment => string.IsNullOrEmpty(site) || shipment.SiteCode == site)
    .OrderBy(shipment => shipment.PromisedDate)
    .ThenBy(shipment => shipment.RequestNo));

app.MapPost("/api/shipments", (ShipmentRequest request) =>
{
    var capacity = capacities.FirstOrDefault(item => item.SiteCode == request.SiteCode);
    if (capacity == null)
    {
        return Results.NotFound(new { error = $"납품 요청을 받을 수 없는 공급사입니다: {request.SiteCode}" });
    }

    if (request.IsValid == false)
    {
        return Results.BadRequest(new { error = "요청 번호와 1 이상의 수량이 필요합니다" });
    }

    var shipment = shipments.GetOrAdd(request.RequestNo, requestNo =>
    {
        var extraDays = (request.Qty - 1) / capacity.WeeklyQty * 7;
        var promisedDate = DateOnly.FromDateTime(DateTime.Now).AddDays(request.LeadTimeDays + extraDays);
        return new Shipment($"SH-{requestNo}", requestNo, capacity.SiteCode, request.ItemCode ?? "", request.Qty, promisedDate.ToString("yyyy-MM-dd"),
            extraDays > 0 ? $"주간 생산량 {capacity.WeeklyQty}개를 넘어 {extraDays}일 더 필요합니다" : "요청한 조달 일수에 맞춰 납품합니다");
    });
    return Results.Ok(shipment);
});

app.MapGet("/notice", () => Results.Content($$"""
    <!DOCTYPE html>
    <html lang="ko">
    <head>
        <meta charset="utf-8">
        <title>공급사 공지</title>
        <link rel="stylesheet" href="notice.css">
    </head>
    <body>
        <h1>공급사 공지</h1>
        <ul>{{string.Concat(capacities.Select(item => $"<li><strong>{item.SiteName}</strong> 주간 생산량 {item.WeeklyQty:N0}개, {item.Notice}</li>"))}}</ul>
        <p>{{DateTime.Now:yyyy-MM-dd HH:mm}} 기준</p>
    </body>
    </html>
    """, "text/html; charset=utf-8"));

app.MapGet("/notice.css", () => Results.Content("body{font-family:sans-serif;font-size:14px;margin:16px;color:#1f2937}h1{font-size:16px}li{margin-bottom:6px}p{color:#6b7280}", "text/css"));

await app.RunAsync();

namespace SupplierApi
{
    record Capacity(string SiteCode, string SiteName, int WeeklyQty, string Notice);

    record ShipmentRequest(string? RequestNo, string? SiteCode, string? ItemCode, int Qty, int LeadTimeDays)
    {
        public bool IsValid => string.IsNullOrWhiteSpace(RequestNo) == false && Qty > 0 && LeadTimeDays >= 0;
    }

    record Shipment(string ShipmentNo, string RequestNo, string SiteCode, string ItemCode, int Qty, string PromisedDate, string Comment);
}
