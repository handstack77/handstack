#:sdk Microsoft.NET.Sdk.Web
#:property TargetFramework=net10.0
#:property Version=1.0.0

using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using HandStack.Demo.EquipmentServer;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

var logFile = builder.Configuration["ApiBridge:LogFile"];
if (string.IsNullOrWhiteSpace(logFile) == false)
{
    builder.Logging.AddProvider(new FileLoggerProvider(logFile));
}

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = null;
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default);
});
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(builder.Configuration.GetValue("Shutdown:TimeoutSeconds", 10)));

var serviceName = builder.Configuration["ApiBridge:ServerID"] ?? "demo-equipment";
var adminToken = builder.Configuration["Admin:Token"];
var state = new AppState();
builder.Services.AddSingleton<EquipmentSimulator>();
builder.Services.AddHealthChecks().AddCheck("ready", () => state.IsReady ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy(state.Phase), tags: ["ready"]);

var app = builder.Build();
app.Lifetime.ApplicationStarted.Register(() => state.Phase = "running");
app.Lifetime.ApplicationStopping.Register(() => state.Phase = "stopping");

app.Use(async (context, next) =>
{
    var globalID = context.Request.Headers["X-HandStack-GlobalID"].ToString();
    if (globalID.Length > 0)
    {
        context.Response.Headers["X-HandStack-GlobalID"] = globalID;
    }

    var started = Stopwatch.GetTimestamp();
    await next(context);
    if (context.Request.Path.StartsWithSegments("/api") == true)
    {
        app.Logger.LogInformation("{Method} {Path} {StatusCode} {ElapsedMs}ms gid={GlobalID}",
            context.Request.Method, context.Request.Path, context.Response.StatusCode, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, globalID);
    }
});

app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new() { Predicate = check => check.Tags.Contains("ready") });

app.MapGet("/api/equipments", (EquipmentSimulator simulator) => simulator.ReadAll(DateTime.Now));
app.MapPost("/api/equipments/{equipmentCode}/commands", (string equipmentCode, CommandRequest request, EquipmentSimulator simulator) =>
{
    var result = simulator.Execute(equipmentCode, request.Command ?? "", DateTime.Now);
    return result.Error is null ? Results.Ok(result.Telemetry) : Results.Json(new ErrorResponse(result.Error), AppJsonContext.Default.ErrorResponse, statusCode: result.StatusCode);
});

var admin = app.MapGroup("/admin");
admin.AddEndpointFilter(async (context, next) =>
{
    var http = context.HttpContext;
    var isAllowed = string.IsNullOrEmpty(adminToken)
        ? http.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address)
        : CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(http.Request.Headers["X-Admin-Token"].ToString()), Encoding.UTF8.GetBytes(adminToken));
    return isAllowed ? await next(context) : Results.Unauthorized();
});
admin.MapGet("/status", () => new StatusResponse(serviceName, state.Phase, state.IsReady, Environment.ProcessId));
admin.MapPost("/drain", () =>
{
    state.IsDraining = true;
    return new AdminResponse("draining");
});
admin.MapPost("/resume", () =>
{
    state.IsDraining = false;
    return new AdminResponse("running");
});
admin.MapPost("/stop", (IHostApplicationLifetime lifetime) =>
{
    lifetime.StopApplication();
    return Results.Accepted(value: new AdminResponse("stopping"));
});

await app.RunAsync();

namespace HandStack.Demo.EquipmentServer
{
    record CommandRequest(string? Command);
    record ErrorResponse(string Error);
    record AdminResponse(string Status);
    record StatusResponse(string Service, string Status, bool Ready, int Pid);
    record Telemetry(string EquipmentCode, string Status, double Temperature, double Vibration, long CycleCount, string AlarmMessage, string CollectedAt);
    record CommandResult(Telemetry? Telemetry, string? Error, int StatusCode);

    sealed class AppState
    {
        public string Phase { get; set; } = "starting";
        public bool IsDraining { get; set; }
        public bool IsReady => Phase == "running" && IsDraining == false;
    }

    sealed class Equipment(string code, double temperature, double vibration, int cycleSeconds, long cycleCount, string status)
    {
        public string Code { get; } = code;
        public double Temperature { get; } = temperature;
        public double Vibration { get; } = vibration;
        public int CycleSeconds { get; } = cycleSeconds;
        public long CycleCount { get; set; } = cycleCount;
        public string Status { get; set; } = status;
        public string AlarmMessage { get; set; } = "";
        public DateTime RunningFrom { get; set; } = DateTime.Now;

        public long CurrentCycleCount(DateTime now)
        {
            return Status == "RUN" ? CycleCount + (long)((now - RunningFrom).TotalSeconds / CycleSeconds) : CycleCount;
        }
    }

    sealed class EquipmentSimulator
    {
        private readonly Lock syncRoot = new();
        private readonly Equipment[] equipments =
        [
            new("SMT-01", 42.0, 1.4, 20, 12840, "IDLE"),
            new("SMT-02", 41.2, 1.3, 20, 11920, "IDLE"),
            new("ASM-01", 31.5, 2.1, 40, 9610, "RUN"),
            new("ASM-02", 30.8, 2.0, 40, 8730, "IDLE"),
            new("TST-01", 27.1, 0.4, 15, 20110, "IDLE"),
            new("PKG-01", 26.3, 1.1, 10, 17450, "IDLE")
        ];

        public Telemetry[] ReadAll(DateTime now)
        {
            lock (syncRoot)
            {
                return [.. equipments.Select(equipment => Read(equipment, now))];
            }
        }

        public CommandResult Execute(string equipmentCode, string command, DateTime now)
        {
            lock (syncRoot)
            {
                var equipment = equipments.FirstOrDefault(item => item.Code.Equals(equipmentCode, StringComparison.OrdinalIgnoreCase));
                if (equipment is null)
                {
                    return new CommandResult(null, $"설비 {equipmentCode}을(를) 찾을 수 없습니다", StatusCodes.Status404NotFound);
                }

                if (equipment.Status == "ALARM" && command != "reset")
                {
                    return new CommandResult(null, "알람을 먼저 해제하세요", StatusCodes.Status409Conflict);
                }

                switch (command)
                {
                    case "start":
                        ChangeStatus(equipment, "RUN", "", now);
                        break;
                    case "stop":
                    case "reset":
                        ChangeStatus(equipment, "IDLE", "", now);
                        break;
                    case "alarm":
                        ChangeStatus(equipment, "ALARM", "진동 상한 초과", now);
                        break;
                    default:
                        return new CommandResult(null, "명령은 start, stop, reset, alarm 가운데 하나여야 합니다", StatusCodes.Status400BadRequest);
                }

                return new CommandResult(Read(equipment, now), null, StatusCodes.Status200OK);
            }
        }

        private static void ChangeStatus(Equipment equipment, string status, string alarmMessage, DateTime now)
        {
            if (equipment.Status == status)
            {
                return;
            }

            equipment.CycleCount = equipment.CurrentCycleCount(now);
            equipment.Status = status;
            equipment.AlarmMessage = alarmMessage;
            equipment.RunningFrom = now;
        }

        private static Telemetry Read(Equipment equipment, DateTime now)
        {
            var wave = Math.Sin((now.TimeOfDay.TotalSeconds + equipment.Code[^1] * 7) / 30);
            var (temperature, vibration) = equipment.Status switch
            {
                "RUN" => (equipment.Temperature + wave * 1.5, equipment.Vibration + wave * 0.2),
                "ALARM" => (equipment.Temperature + 12 + wave, equipment.Vibration + 6 + wave * 0.5),
                _ => (equipment.Temperature - 4 + wave * 0.3, 0.1)
            };
            return new Telemetry(equipment.Code, equipment.Status, Math.Round(temperature, 1), Math.Round(vibration, 2), equipment.CurrentCycleCount(now), equipment.AlarmMessage, now.ToString("yyyy-MM-dd HH:mm:ss"));
        }
    }

    sealed class FileLoggerProvider : ILoggerProvider
    {
        private readonly Lock syncRoot = new();
        private readonly StreamWriter writer;

        public FileLoggerProvider(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
        }

        public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

        public void Dispose()
        {
            lock (syncRoot)
            {
                writer.Dispose();
            }
        }

        private void Write(string line)
        {
            lock (syncRoot)
            {
                writer.WriteLine(line);
            }
        }

        private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel) == false || (logLevel < LogLevel.Warning && category.StartsWith("Microsoft", StringComparison.Ordinal) == true))
                {
                    return;
                }

                provider.Write($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel}] {formatter(state, exception)}{(exception is null ? "" : Environment.NewLine + exception)}");
            }
        }
    }

    [JsonSerializable(typeof(Telemetry))]
    [JsonSerializable(typeof(Telemetry[]))]
    [JsonSerializable(typeof(CommandRequest))]
    [JsonSerializable(typeof(ErrorResponse))]
    [JsonSerializable(typeof(AdminResponse))]
    [JsonSerializable(typeof(StatusResponse))]
    partial class AppJsonContext : JsonSerializerContext;
}
