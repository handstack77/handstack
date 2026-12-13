#:sdk Microsoft.NET.Sdk.Web
#:property TargetFramework=net10.0
#:property Version=1.0.0

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

builder.Logging.AddSimpleConsole(o =>
{
    o.SingleLine = true;
    o.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
});

var logFile = builder.Configuration["ApiBridge:LogFile"];
if (!string.IsNullOrWhiteSpace(logFile))
{
    builder.Logging.AddProvider(new FileLoggerProvider(logFile));
}

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default));

var serviceName = builder.Configuration["ApiBridge:ServerID"] is { Length: > 0 } configuredName ? configuredName : "todo-api";
var state = new AppState();
builder.Services.AddSingleton(state);
builder.Services.AddSingleton<TodoStore>();

builder.Services.AddHealthChecks()
    .AddCheck("ready", () => state.Ready
        ? HealthCheckResult.Healthy()
        : HealthCheckResult.Unhealthy(state.Phase), tags: ["ready"]);

var shutdownSeconds = builder.Configuration.GetValue("Shutdown:TimeoutSeconds", 20);
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(shutdownSeconds));

var app = builder.Build();
var log = app.Logger;
var adminToken = app.Configuration["Admin:Token"];

app.Lifetime.ApplicationStarted.Register(() =>
{
    state.MarkStarted();
    log.LogInformation("시작 완료: service={Service}, pid={Pid}, env={Env}, version={Version}",
        serviceName, Environment.ProcessId, app.Environment.EnvironmentName, AppInfo.Version);
});
app.Lifetime.ApplicationStopping.Register(() =>
{
    state.MarkStopping();
    log.LogInformation("종료 시작: 처리 중 요청 {InFlight}건, 최대 {Seconds}초 대기", state.InFlight, shutdownSeconds);
});
app.Lifetime.ApplicationStopped.Register(() =>
    log.LogInformation("종료 완료: 총 {Total}건 처리", state.Total));

app.Use(async (ctx, next) =>
{
    var globalId = ctx.Request.Headers[ApiBridgeHeaders.GlobalId].ToString();
    if (globalId.Length > 0)
    {
        ctx.Response.Headers[ApiBridgeHeaders.GlobalId] = globalId;
    }

    var isProbe = ctx.Request.Path.StartsWithSegments("/health");
    var started = Stopwatch.GetTimestamp();
    state.Begin();
    var failed = false;
    try
    {
        await next(ctx);
        failed = ctx.Response.StatusCode >= 500;
    }
    catch (Exception exception) when (!ctx.Response.HasStarted)
    {
        failed = true;
        log.LogError(exception, "처리 오류 {Method} {Path} gid={GlobalId}", ctx.Request.Method, ctx.Request.Path, globalId);
        ctx.Response.Clear();
        ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await ctx.Response.WriteAsJsonAsync(new ErrorResponse("서버 처리 중 오류가 발생했습니다."), AppJsonContext.Default.ErrorResponse);
    }
    finally
    {
        state.End(failed);
        if (!isProbe)
        {
            log.LogInformation("{Method} {Path} {StatusCode} {ElapsedMs}ms gid={GlobalId}",
                ctx.Request.Method, ctx.Request.Path, ctx.Response.StatusCode,
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, globalId);
        }
    }
});

app.MapHealthChecks("/health/live", new() { Predicate = _ => false, ResponseWriter = HealthWriter.Write });
app.MapHealthChecks("/health/ready", new() { Predicate = r => r.Tags.Contains("ready"), ResponseWriter = HealthWriter.Write });

app.MapGet("/", () => new ServiceInfo(serviceName, AppInfo.Version, app.Environment.EnvironmentName));

var todos = app.MapGroup("/api/todos");
todos.MapGet("/", (string? q, TodoStore store) => store.All(q));
todos.MapGet("/{id:int}", (int id, TodoStore store) =>
    store.Find(id) is { } todo ? Results.Ok(todo) : Results.NotFound(new ErrorResponse($"할 일 {id}를 찾을 수 없습니다.")));
todos.MapPost("/", (CreateTodo input, TodoStore store) =>
{
    if (string.IsNullOrWhiteSpace(input.Title))
    {
        return Results.BadRequest(new ErrorResponse("title은 비워 둘 수 없습니다."));
    }

    var todo = store.Add(input.Title.Trim());
    return Results.Created($"/api/todos/{todo.Id}", todo);
});
todos.MapPut("/{id:int}/done", (int id, TodoStore store) =>
    store.Complete(id) is { } todo ? Results.Ok(todo) : Results.NotFound(new ErrorResponse($"할 일 {id}를 찾을 수 없습니다.")));
todos.MapDelete("/{id:int}", (int id, TodoStore store) =>
    store.Remove(id) ? Results.Ok(new DeleteResult(id, true)) : Results.NotFound(new ErrorResponse($"할 일 {id}를 찾을 수 없습니다.")));

var admin = app.MapGroup("/admin");
admin.AddEndpointFilter(async (ctx, next) =>
{
    var http = ctx.HttpContext;
    var allowed = string.IsNullOrEmpty(adminToken)
        ? http.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
        : CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(http.Request.Headers[ApiBridgeHeaders.AdminToken].ToString()),
            Encoding.UTF8.GetBytes(adminToken));
    return allowed ? await next(ctx) : Results.Unauthorized();
});

admin.MapGet("/status", () => StatusResponse.Capture(serviceName, state, app.Environment.EnvironmentName));
admin.MapPost("/drain", () =>
{
    state.SetDraining(true);
    log.LogWarning("관리 명령: drain");
    return new AdminResult("draining", "준비 상태를 내렸습니다. /health/ready가 503을 반환합니다.");
});
admin.MapPost("/resume", () =>
{
    state.SetDraining(false);
    log.LogWarning("관리 명령: resume");
    return new AdminResult(state.Phase, "준비 상태를 복구했습니다.");
});
admin.MapPost("/stop", (IHostApplicationLifetime lifetime) =>
{
    log.LogWarning("관리 명령: stop");
    lifetime.StopApplication();
    return Results.Accepted(value: new AdminResult("stopping", "정상 종료를 시작했습니다."));
});

app.Run();

record Todo(int Id, string Title, bool Done, DateTimeOffset CreatedAt);
record CreateTodo(string? Title);
record DeleteResult(int Id, bool Deleted);
record ErrorResponse(string Error);
record ServiceInfo(string Service, string Version, string Environment);
record AdminResult(string Status, string Message);
record HealthEntry(string Name, string Status, string? Description, double DurationMs);
record HealthResponse(string Status, double DurationMs, HealthEntry[] Checks);
record RequestStats(long Total, long Failed, int InFlight);
record MemoryStats(double WorkingSetMb, double GcHeapMb, int Gen0, int Gen1, int Gen2);
record StatusResponse(
    string Service, string Version, string Environment, string Status, bool Ready,
    int Pid, string Host, DateTimeOffset StartedAt, long UptimeSeconds,
    RequestStats Requests, MemoryStats Memory, int Threads, string Runtime, string Os)
{
    public static StatusResponse Capture(string service, AppState s, string environment)
    {
        using var p = Process.GetCurrentProcess();
        return new StatusResponse(
            service, AppInfo.Version, environment, s.Phase, s.Ready,
            System.Environment.ProcessId, System.Environment.MachineName, s.StartedAt,
            (long)(DateTimeOffset.UtcNow - s.StartedAt).TotalSeconds,
            new RequestStats(s.Total, s.Failed, s.InFlight),
            new MemoryStats(
                Math.Round(p.WorkingSet64 / 1048576.0, 1),
                Math.Round(GC.GetTotalMemory(false) / 1048576.0, 1),
                GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)),
            p.Threads.Count, RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription);
    }
}

static class ApiBridgeHeaders
{
    public const string GlobalId = "X-HandStack-GlobalID";
    public const string AdminToken = "X-Admin-Token";
}

static class AppInfo
{
    public static readonly string Version =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0] ?? "unknown";
}

sealed class AppState
{
    long _total, _failed;
    int _inFlight;
    volatile bool _started, _draining, _stopping;

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
    public long Total => Interlocked.Read(ref _total);
    public long Failed => Interlocked.Read(ref _failed);
    public int InFlight => Volatile.Read(ref _inFlight);
    public bool Ready => _started && !_draining && !_stopping;
    public string Phase => _stopping ? "stopping" : !_started ? "starting" : _draining ? "draining" : "running";

    public void MarkStarted() => _started = true;
    public void MarkStopping() => _stopping = true;
    public void SetDraining(bool on) => _draining = on;
    public void Begin() { Interlocked.Increment(ref _total); Interlocked.Increment(ref _inFlight); }
    public void End(bool failed)
    {
        Interlocked.Decrement(ref _inFlight);
        if (failed) Interlocked.Increment(ref _failed);
    }
}

sealed class TodoStore
{
    readonly ConcurrentDictionary<int, Todo> _items = new();
    int _nextId;

    public Todo[] All(string? keyword) =>
        [.. _items.Values
            .Where(t => string.IsNullOrWhiteSpace(keyword) || t.Title.Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.Id)];
    public Todo? Find(int id) => _items.GetValueOrDefault(id);
    public Todo Add(string title)
    {
        var todo = new Todo(Interlocked.Increment(ref _nextId), title, false, DateTimeOffset.UtcNow);
        _items[todo.Id] = todo;
        return todo;
    }
    public Todo? Complete(int id)
    {
        while (_items.TryGetValue(id, out var current))
        {
            var updated = current with { Done = true };
            if (_items.TryUpdate(id, updated, current)) return updated;
        }
        return null;
    }
    public bool Remove(int id) => _items.TryRemove(id, out _);
}

static class HealthWriter
{
    public static Task Write(HttpContext ctx, HealthReport report)
    {
        ctx.Response.ContentType = "application/json; charset=utf-8";
        var body = new HealthResponse(
            report.Status.ToString(),
            Math.Round(report.TotalDuration.TotalMilliseconds, 2),
            [.. report.Entries.Select(e => new HealthEntry(
                e.Key, e.Value.Status.ToString(), e.Value.Description,
                Math.Round(e.Value.Duration.TotalMilliseconds, 2)))]);
        return JsonSerializer.SerializeAsync(ctx.Response.Body, body, AppJsonContext.Default.HealthResponse);
    }
}

sealed class FileLoggerProvider : ILoggerProvider
{
    readonly StreamWriter _writer;
    readonly Lock _sync = new();

    public FileLoggerProvider(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        lock (_sync) _writer.Dispose();
    }

    void Write(string line)
    {
        lock (_sync)
        {
            try { _writer.WriteLine(line); }
            catch (ObjectDisposedException) { }
        }
    }

    sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            if (logLevel < LogLevel.Warning && category.StartsWith("Microsoft", StringComparison.Ordinal)) return;
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel.ToString()[..3].ToUpperInvariant()}] {category}: {formatter(state, exception)}";
            provider.Write(exception is null ? line : line + Environment.NewLine + exception);
        }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Todo))]
[JsonSerializable(typeof(Todo[]))]
[JsonSerializable(typeof(CreateTodo))]
[JsonSerializable(typeof(DeleteResult))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(ServiceInfo))]
[JsonSerializable(typeof(AdminResult))]
[JsonSerializable(typeof(HealthResponse))]
[JsonSerializable(typeof(StatusResponse))]
partial class AppJsonContext : JsonSerializerContext;
