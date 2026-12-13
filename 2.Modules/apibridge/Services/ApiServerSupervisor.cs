using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using apibridge.Entity;
using apibridge.Extensions;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace apibridge.Services
{
    public sealed class ApiServerSupervisor(IHttpClientFactory httpClientFactory, Serilog.ILogger logger) : IDisposable
    {
        private const int UnixSigterm = 15;
        private static readonly TimeSpan restartWindow = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan processStartTolerance = TimeSpan.FromSeconds(2);
        private static readonly string[] inheritedVariablesToRemove =
        [
            "ASPNETCORE_URLS", "ASPNETCORE_HTTP_PORTS", "ASPNETCORE_HTTPS_PORTS", "ASPNETCORE_HOSTINGSTARTUPASSEMBLIES",
            "DOTNET_STARTUP_HOOKS", "DOTNET_LAUNCH_PROFILE", "DOTNET_WATCH", "ACK_ENVIRONMENT"
        ];

        private readonly ConcurrentDictionary<string, ApiServerRuntime> runtimes = new(StringComparer.OrdinalIgnoreCase);
        private readonly IHttpClientFactory httpClientFactory = httpClientFactory;
        private readonly Serilog.ILogger logger = logger;
        private bool isDisposed;

        public IReadOnlyList<ApiServerSnapshot> GetSnapshots()
        {
            var serverIDs = ApiServerRegistry.GetAll().Select(item => item.ServerID)
                .Concat(runtimes.Values.Where(item => item.IsProcessAlive()).Select(item => item.ServerID))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase);

            return serverIDs.Select(GetSnapshot).Where(item => item != null).Select(item => item!).ToList();
        }

        public ApiServerSnapshot? GetSnapshot(string serverID)
        {
            var definition = ApiServerRegistry.Get(serverID);
            runtimes.TryGetValue(serverID, out var runtime);
            definition ??= runtime?.Definition;
            if (definition == null)
            {
                return null;
            }

            var status = runtime?.LastStatus;
            var snapshot = new ApiServerSnapshot
            {
                ServerID = definition.ServerID,
                Name = definition.Name,
                Use = definition.Use,
                ManagementMode = definition.ManagementMode,
                LaunchType = definition.IsProcessMode ? definition.LaunchType : "",
                BaseUrl = definition.ResolvedBaseUrl,
                Status = runtime?.Status ?? (definition.IsProcessMode ? ServerStatuses.Stopped : ServerStatuses.Unreachable),
                Ready = runtime?.Ready ?? false,
                Pid = runtime?.Pid ?? status?.Value<int?>("pid"),
                LogCaptured = runtime?.OwnsProcess == true && runtime.IsProcessAlive(),
                Version = status?.Value<string>("version") ?? "",
                Environment = status?.Value<string>("environment") ?? "",
                StartedAt = status?["startedAt"]?.ToString(Formatting.None).Trim('"') ?? runtime?.StartedAt?.ToString("o") ?? "",
                UptimeSeconds = status?.Value<long?>("uptimeSeconds"),
                RequestsTotal = status?["requests"]?.Value<long?>("total"),
                RequestsFailed = status?["requests"]?.Value<long?>("failed"),
                InFlight = status?["requests"]?.Value<int?>("inFlight"),
                WorkingSetMb = status?["memory"]?.Value<double?>("workingSetMb"),
                GcHeapMb = status?["memory"]?.Value<double?>("gcHeapMb"),
                Threads = status?.Value<int?>("threads"),
                Runtime = status?.Value<string>("runtime") ?? "",
                Os = status?.Value<string>("os") ?? "",
                AutoStart = definition.AutoStart,
                RestartPolicy = definition.IsProcessMode ? definition.RestartPolicy : "",
                RestartCount = runtime?.RestartCount ?? 0,
                LastExitCode = runtime?.LastExitCode,
                LastError = runtime?.LastError ?? "",
                LastCheckedAt = runtime?.LastCheckedAt?.ToString("o") ?? "",
                Comment = definition.Comment
            };

            return snapshot;
        }

        public Task<ServerOperationResult> StartAsync(string serverID, CancellationToken cancellationToken = default)
        {
            return RunExclusiveAsync(serverID, "start", (definition, runtime) => StartWithGuardAsync(definition, runtime, cancellationToken));
        }

        private async Task<ServerOperationResult> StartWithGuardAsync(ApiServerDefinition definition, ApiServerRuntime runtime, CancellationToken cancellationToken)
        {
            runtime.IsStarting = true;
            try
            {
                return await StartCoreAsync(definition, runtime, cancellationToken);
            }
            finally
            {
                runtime.IsStarting = false;
            }
        }

        public Task<ServerOperationResult> StopAsync(string serverID, CancellationToken cancellationToken = default)
        {
            return RunExclusiveAsync(serverID, "stop", (definition, runtime) => StopCoreAsync(definition, runtime, cancellationToken));
        }

        public Task<ServerOperationResult> RestartAsync(string serverID, CancellationToken cancellationToken = default)
        {
            return RunExclusiveAsync(serverID, "restart", async (definition, runtime) =>
            {
                if (definition.IsProcessMode == false)
                {
                    return Fail(definition.ServerID, "restart", runtime, "External 모드 서버는 apibridge가 다시 시작할 수 없습니다");
                }

                var stopResult = await StopCoreAsync(definition, runtime, cancellationToken);
                if (stopResult.Success == false)
                {
                    stopResult.Action = "restart";
                    return stopResult;
                }

                var startResult = await StartWithGuardAsync(definition, runtime, cancellationToken);
                startResult.Action = "restart";
                return startResult;
            });
        }

        public Task<ServerOperationResult> DrainAsync(string serverID, CancellationToken cancellationToken = default)
        {
            return RunExclusiveAsync(serverID, "drain", (definition, runtime) => SendAdminCommandAsync(definition, runtime, "drain", cancellationToken));
        }

        public Task<ServerOperationResult> ResumeAsync(string serverID, CancellationToken cancellationToken = default)
        {
            return RunExclusiveAsync(serverID, "resume", (definition, runtime) => SendAdminCommandAsync(definition, runtime, "resume", cancellationToken));
        }

        public Task<ServerOperationResult> ExecuteAsync(string action, string serverID, CancellationToken cancellationToken = default)
        {
            return action.ToLowerInvariant() switch
            {
                "start" => StartAsync(serverID, cancellationToken),
                "stop" => StopAsync(serverID, cancellationToken),
                "restart" => RestartAsync(serverID, cancellationToken),
                "drain" => DrainAsync(serverID, cancellationToken),
                "resume" => ResumeAsync(serverID, cancellationToken),
                _ => Task.FromResult(new ServerOperationResult { ServerID = serverID, Action = action, Success = false, Message = $"지원하지 않는 관리 동작 '{action}'" })
            };
        }

        public bool IsAcceptingTraffic(ApiServerDefinition definition, out string reason)
        {
            ArgumentNullException.ThrowIfNull(definition);
            reason = "";
            if (definition.Use == false)
            {
                reason = $"서버 '{definition.ServerID}'는 사용 중지(Use=false) 상태입니다";
                return false;
            }

            if (runtimes.TryGetValue(definition.ServerID, out var runtime) == false)
            {
                if (definition.IsProcessMode)
                {
                    reason = $"서버 '{definition.ServerID}'가 실행 중이 아닙니다";
                    return false;
                }

                return true;
            }

            if (definition.IsProcessMode && runtime.IsProcessAlive() == false)
            {
                reason = $"서버 '{definition.ServerID}'가 실행 중이 아닙니다 ({runtime.Status})";
                return false;
            }

            if (runtime.Status is ServerStatuses.Draining or ServerStatuses.Stopping)
            {
                reason = $"서버 '{definition.ServerID}'가 트래픽을 받지 않는 상태입니다 ({runtime.Status})";
                return false;
            }

            return true;
        }

        public void RestoreStates()
        {
            var stateBasePath = ModuleConfiguration.StateBasePath;
            if (string.IsNullOrWhiteSpace(stateBasePath) || Directory.Exists(stateBasePath) == false)
            {
                return;
            }

            foreach (var stateFilePath in Directory.GetFiles(stateBasePath, "*.json"))
            {
                try
                {
                    var state = JsonConvert.DeserializeObject<ApiServerProcessState>(File.ReadAllText(stateFilePath));
                    var definition = state == null ? null : ApiServerRegistry.Get(state.ServerID);
                    if (state == null || definition == null || definition.IsProcessMode == false)
                    {
                        logger.Warning("[{LogCategory}] 서버 정의가 없어 재부착하지 않음 - {StateFilePath}", "ApiServerSupervisor/RestoreStates", stateFilePath);
                        continue;
                    }

                    var process = TryGetMatchingProcess(state.Pid, state.ProcessStartTime);
                    if (process == null)
                    {
                        File.Delete(stateFilePath);
                        continue;
                    }

                    var runtime = GetRuntime(definition);
                    runtime.Generation++;
                    AttachProcess(runtime, process, ownsProcess: false);
                    runtime.StartedAt = state.StartedAt;
                    runtime.Status = ServerStatuses.Starting;
                    logger.Information("[{LogCategory}] {ServerID} 실행 중인 프로세스 재부착 pid={Pid}", "ApiServerSupervisor/RestoreStates", definition.ServerID, state.Pid);
                }
                catch (Exception exception)
                {
                    logger.Warning(exception, "[{LogCategory}] 상태 파일 확인 필요 - {StateFilePath}", "ApiServerSupervisor/RestoreStates", stateFilePath);
                }
            }
        }

        public async Task AutoStartAsync(CancellationToken cancellationToken)
        {
            foreach (var definition in ApiServerRegistry.GetAll().Where(item => item.Use && item.AutoStart && item.IsProcessMode))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (runtimes.TryGetValue(definition.ServerID, out var runtime) && runtime.IsProcessAlive())
                {
                    continue;
                }

                var result = await StartAsync(definition.ServerID, cancellationToken);
                logger.Information("[{LogCategory}] AutoStart {ServerID}: {Success} {Message}", "ApiServerSupervisor/AutoStart", definition.ServerID, result.Success, result.Message);
            }
        }

        public async Task MonitorAsync(CancellationToken cancellationToken)
        {
            foreach (var definition in ApiServerRegistry.GetAll())
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                var runtime = GetRuntime(definition);
                if (await runtime.OperationLock.WaitAsync(0, cancellationToken) == false)
                {
                    continue;
                }

                try
                {
                    if (runtime.Process != null && runtime.IsProcessAlive() == false)
                    {
                        HandleProcessExit(runtime, runtime.Generation, runtime.Process);
                    }

                    if (definition.Use)
                    {
                        await RefreshCoreAsync(definition, runtime, cancellationToken);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.Warning(exception, "[{LogCategory}] {ServerID} 상태 확인 오류", "ApiServerSupervisor/MonitorAsync", definition.ServerID);
                }
                finally
                {
                    runtime.OperationLock.Release();
                }
            }
        }

        public async Task<ApiServerSnapshot?> RefreshAsync(string serverID, CancellationToken cancellationToken = default)
        {
            var definition = ApiServerRegistry.Get(serverID);
            if (definition == null)
            {
                return GetSnapshot(serverID);
            }

            var runtime = GetRuntime(definition);
            if (await runtime.OperationLock.WaitAsync(TimeSpan.FromSeconds(1), cancellationToken))
            {
                try
                {
                    await RefreshCoreAsync(definition, runtime, cancellationToken);
                }
                finally
                {
                    runtime.OperationLock.Release();
                }
            }

            return GetSnapshot(serverID);
        }

        public List<string> ReadLogLines(string serverID, string source, int lines)
        {
            var count = Math.Clamp(lines <= 0 ? 200 : lines, 1, Math.Max(1, ModuleConfiguration.MaxLogLines));
            var fileName = source.Equals("app", StringComparison.OrdinalIgnoreCase) ? "app.log" : "console.log";
            var filePath = GetServerLogPath(serverID, fileName);
            if (File.Exists(filePath) == false)
            {
                return [];
            }

            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var maxBytes = Math.Min(stream.Length, Math.Max(65536L, count * 1024L));
            stream.Seek(-maxBytes, SeekOrigin.End);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var content = reader.ReadToEnd();
            var result = content.Split('\n').Select(item => item.TrimEnd('\r')).ToList();
            if (maxBytes < stream.Length && result.Count > 0)
            {
                result.RemoveAt(0);
            }

            if (result.Count > 0 && result[^1].Length == 0)
            {
                result.RemoveAt(result.Count - 1);
            }

            return result.Skip(Math.Max(0, result.Count - count)).ToList();
        }

        public static string GetServerLogPath(string serverID, string fileName)
        {
            return Path.Combine(ModuleConfiguration.ServerLogBasePath, serverID, fileName);
        }

        private async Task<ServerOperationResult> RunExclusiveAsync(string serverID, string action, Func<ApiServerDefinition, ApiServerRuntime, Task<ServerOperationResult>> operation)
        {
            var definition = ApiServerRegistry.Get(serverID);
            runtimes.TryGetValue(serverID ?? "", out var existingRuntime);
            if (definition == null && action == "stop" && existingRuntime != null)
            {
                definition = existingRuntime.Definition;
            }

            if (definition == null)
            {
                return new ServerOperationResult { ServerID = serverID ?? "", Action = action, Success = false, Message = $"서버 정의 '{serverID}'를 찾을 수 없습니다" };
            }

            if (definition.Use == false && action is "start" or "restart")
            {
                return new ServerOperationResult { ServerID = definition.ServerID, Action = action, Success = false, Message = "사용 중지(Use=false)된 서버입니다" };
            }

            var runtime = GetRuntime(definition);
            await runtime.OperationLock.WaitAsync();
            try
            {
                var result = await operation(definition, runtime);
                result.ServerID = definition.ServerID;
                result.Action = string.IsNullOrWhiteSpace(result.Action) ? action : result.Action;
                result.Status = runtime.Status;
                logger.Information("[{LogCategory}] {Action} {ServerID}: {Success} {Message}", "ApiServerSupervisor/" + action, action, definition.ServerID, result.Success, result.Message);
                return result;
            }
            catch (Exception exception)
            {
                runtime.LastError = exception.Message;
                logger.Error(exception, "[{LogCategory}] {Action} {ServerID} 오류", "ApiServerSupervisor/" + action, action, definition.ServerID);
                return Fail(definition.ServerID, action, runtime, $"{action} 처리 중 오류: {exception.Message}");
            }
            finally
            {
                runtime.OperationLock.Release();
            }
        }

        private ApiServerRuntime GetRuntime(ApiServerDefinition definition)
        {
            var runtime = runtimes.GetOrAdd(definition.ServerID, _ => new ApiServerRuntime(definition));
            if (ApiServerRegistry.Get(definition.ServerID) is { } latest)
            {
                runtime.Definition = latest;
            }

            return runtime;
        }

        private async Task<ServerOperationResult> StartCoreAsync(ApiServerDefinition definition, ApiServerRuntime runtime, CancellationToken cancellationToken)
        {
            if (definition.IsProcessMode == false)
            {
                return Fail(definition.ServerID, "start", runtime, "External 모드 서버는 apibridge가 시작할 수 없습니다");
            }

            if (runtime.IsProcessAlive())
            {
                return new ServerOperationResult { Success = true, Message = $"이미 실행 중입니다 (pid {runtime.Pid})" };
            }

            if (await IsReadyAsync(definition, cancellationToken))
            {
                return Fail(definition.ServerID, "start", runtime, $"{definition.ResolvedBaseUrl}에 apibridge가 관리하지 않는 서버가 이미 응답합니다. 포트를 확인하세요");
            }

            runtime.StopRequested = false;
            runtime.Status = ServerStatuses.Starting;
            runtime.Ready = false;
            runtime.LastError = "";
            runtime.LastStatus = null;
            var consoleLogPath = GetServerLogPath(definition.ServerID, "console.log");
            runtime.WriteConsole(consoleLogPath, "apibridge", $"시작 요청: {definition.LaunchType} {definition.ResolvedWorkingDirectory}");

            var launch = await PrepareLaunchAsync(definition, runtime, consoleLogPath, cancellationToken);
            if (launch.Error != null)
            {
                runtime.Status = ServerStatuses.Failed;
                return Fail(definition.ServerID, "start", runtime, launch.Error);
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = launch.FileName,
                Arguments = launch.Arguments,
                WorkingDirectory = launch.WorkingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = false,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            PrepareEnvironment(startInfo);
            foreach (var item in definition.Environment)
            {
                if (string.IsNullOrWhiteSpace(item.Key) == false)
                {
                    startInfo.Environment[item.Key] = item.Value;
                }
            }

            startInfo.Environment["ASPNETCORE_URLS"] = $"http://{definition.BindAddress}:{definition.Port}";
            startInfo.Environment["ApiBridge__ServerID"] = definition.ServerID;
            startInfo.Environment["ApiBridge__LogFile"] = Path.GetFullPath(GetServerLogPath(definition.ServerID, "app.log"));
            if (string.IsNullOrEmpty(definition.AdminToken) == false)
            {
                startInfo.Environment["Admin__Token"] = definition.AdminToken;
            }
            else
            {
                startInfo.Environment.Remove("Admin__Token");
            }

            var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) => runtime.WriteConsole(consoleLogPath, "out", e.Data);
            process.ErrorDataReceived += (_, e) => runtime.WriteConsole(consoleLogPath, "err", e.Data);
            if (process.Start() == false)
            {
                runtime.Status = ServerStatuses.Failed;
                return Fail(definition.ServerID, "start", runtime, "프로세스를 시작하지 못했습니다");
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            runtime.Generation++;
            AttachProcess(runtime, process, ownsProcess: true);
            runtime.StartedAt = DateTimeOffset.Now;
            SaveState(definition, runtime, process);

            var deadline = DateTimeOffset.Now.AddSeconds(definition.StartTimeoutSeconds);
            while (DateTimeOffset.Now < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (runtime.IsProcessAlive() == false)
                {
                    var tail = string.Join(Environment.NewLine, ReadLogLines(definition.ServerID, "console", 15));
                    runtime.Status = ServerStatuses.Failed;
                    return Fail(definition.ServerID, "start", runtime, $"시작 중 프로세스가 종료됐습니다 (exit {runtime.LastExitCode}). console.log 마지막 부분:{Environment.NewLine}{tail}");
                }

                if (await IsReadyAsync(definition, cancellationToken))
                {
                    await RefreshCoreAsync(definition, runtime, cancellationToken);
                    return new ServerOperationResult { Success = true, Message = $"시작했습니다 (pid {runtime.Pid}, {definition.ResolvedBaseUrl})" };
                }

                await Task.Delay(500, cancellationToken);
            }

            runtime.Status = ServerStatuses.Unreachable;
            runtime.LastError = $"{definition.StartTimeoutSeconds}초 안에 준비 상태가 되지 않았습니다";
            return Fail(definition.ServerID, "start", runtime, $"프로세스(pid {runtime.Pid})는 실행 중이지만 {definition.StartTimeoutSeconds}초 안에 /health/ready가 200이 되지 않았습니다");
        }

        private async Task<ServerOperationResult> StopCoreAsync(ApiServerDefinition definition, ApiServerRuntime runtime, CancellationToken cancellationToken)
        {
            var timeout = TimeSpan.FromSeconds(definition.StopTimeoutSeconds);
            if (definition.IsProcessMode == false)
            {
                var accepted = await PostAdminAsync(definition, "/admin/stop", cancellationToken);
                if (accepted.Success == false)
                {
                    return Fail(definition.ServerID, "stop", runtime, accepted.Message);
                }

                var stopped = await WaitUntilAsync(async () => await IsLiveAsync(definition, cancellationToken) == false, timeout, cancellationToken);
                runtime.Status = stopped ? ServerStatuses.Stopped : ServerStatuses.Stopping;
                runtime.Ready = false;
                return new ServerOperationResult { Success = stopped, Message = stopped ? "정상 종료를 확인했습니다" : $"종료 요청은 접수됐지만 {definition.StopTimeoutSeconds}초 안에 응답이 멈추지 않았습니다" };
            }

            if (runtime.IsProcessAlive() == false)
            {
                runtime.Process = null;
                runtime.Status = ServerStatuses.Stopped;
                runtime.Ready = false;
                DeleteState(definition.ServerID);
                return new ServerOperationResult { Success = true, Message = "실행 중이 아닙니다" };
            }

            var process = runtime.Process!;
            var pid = runtime.Pid ?? process.Id;
            runtime.StopRequested = true;
            runtime.Status = ServerStatuses.Stopping;
            runtime.Ready = false;

            var graceful = await PostAdminAsync(definition, "/admin/stop", cancellationToken);
            if (graceful.Success == false && OperatingSystem.IsWindows() == false)
            {
                SendSigterm(pid);
            }

            var exited = await WaitForExitAsync(process, timeout, cancellationToken);
            if (exited == false && graceful.Success == true && OperatingSystem.IsWindows() == false)
            {
                SendSigterm(pid);
                exited = await WaitForExitAsync(process, TimeSpan.FromSeconds(5), cancellationToken);
            }

            var message = "정상 종료했습니다";
            if (exited == false)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    logger.Warning(exception, "[{LogCategory}] {ServerID} 강제 종료 오류", "ApiServerSupervisor/Stop", definition.ServerID);
                }

                exited = await WaitForExitAsync(process, TimeSpan.FromSeconds(5), cancellationToken);
                message = $"{definition.StopTimeoutSeconds}초 안에 끝나지 않아 강제 종료했습니다";
            }

            HandleProcessExit(runtime, runtime.Generation, process);
            runtime.WriteConsole(GetServerLogPath(definition.ServerID, "console.log"), "apibridge", $"중지: {message}");
            return new ServerOperationResult { Success = exited, Message = exited ? $"{message} (pid {pid})" : $"프로세스(pid {pid}) 종료를 확인하지 못했습니다" };
        }

        private async Task<ServerOperationResult> SendAdminCommandAsync(ApiServerDefinition definition, ApiServerRuntime runtime, string command, CancellationToken cancellationToken)
        {
            if (definition.IsProcessMode && runtime.IsProcessAlive() == false)
            {
                return Fail(definition.ServerID, command, runtime, "실행 중이 아닙니다");
            }

            var result = await PostAdminAsync(definition, "/admin/" + command, cancellationToken);
            await RefreshCoreAsync(definition, runtime, cancellationToken);
            return new ServerOperationResult { Success = result.Success, Message = result.Message };
        }

        private async Task RefreshCoreAsync(ApiServerDefinition definition, ApiServerRuntime runtime, CancellationToken cancellationToken)
        {
            runtime.LastCheckedAt = DateTimeOffset.Now;
            if (definition.IsProcessMode && runtime.IsProcessAlive() == false)
            {
                runtime.Ready = false;
                runtime.LastStatus = null;
                if (runtime.Status != ServerStatuses.Failed)
                {
                    runtime.Status = ServerStatuses.Stopped;
                }

                return;
            }

            var health = await GetReadyAsync(definition, cancellationToken);
            runtime.Ready = health.Ready;
            if (health.Reachable == false)
            {
                runtime.LastStatus = null;
                var withinStartWindow = runtime.StartedAt != null && DateTimeOffset.Now - runtime.StartedAt.Value < TimeSpan.FromSeconds(definition.StartTimeoutSeconds);
                runtime.Status = definition.IsProcessMode && withinStartWindow ? ServerStatuses.Starting : ServerStatuses.Unreachable;
                return;
            }

            var status = await GetAdminStatusAsync(definition, cancellationToken);
            runtime.LastStatus = status;
            var phase = status?.Value<string>("status") ?? health.Phase;
            runtime.Status = phase?.ToLowerInvariant() switch
            {
                "running" => ServerStatuses.Running,
                "draining" => ServerStatuses.Draining,
                "stopping" => ServerStatuses.Stopping,
                "starting" => ServerStatuses.Starting,
                _ => health.Ready ? ServerStatuses.Running : ServerStatuses.Starting
            };

            if (runtime.Status == ServerStatuses.Running)
            {
                runtime.LastError = "";
            }
        }

        private async Task<(string FileName, string Arguments, string WorkingDirectory, string? Error)> PrepareLaunchAsync(ApiServerDefinition definition, ApiServerRuntime runtime, string consoleLogPath, CancellationToken cancellationToken)
        {
            var workingDirectory = definition.ResolvedWorkingDirectory;
            if (Directory.Exists(workingDirectory) == false)
            {
                return ("", "", "", $"WorkingDirectory가 없습니다: {workingDirectory}");
            }

            var dotnet = string.IsNullOrWhiteSpace(ModuleConfiguration.DotNetExecutablePath) ? "dotnet" : ModuleConfiguration.DotNetExecutablePath;
            if (definition.IsSourceLaunch)
            {
                var sourcePath = Path.GetFullPath(definition.SourceFile, workingDirectory);
                if (File.Exists(sourcePath) == false || sourcePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) == false)
                {
                    return ("", "", "", $"SourceFile을 찾을 수 없습니다: {sourcePath}");
                }

                var buildTimeout = TimeSpan.FromSeconds(Math.Max(30, ModuleConfiguration.BuildTimeoutSeconds));
                var build = await RunToCompletionAsync(dotnet, $"build {Quote(sourcePath)} -c Release --nologo", workingDirectory, buildTimeout, line => runtime.WriteConsole(consoleLogPath, "build", line), cancellationToken);
                if (build.ExitCode != 0)
                {
                    var tail = string.Join(Environment.NewLine, build.Lines.TakeLast(15));
                    return ("", "", "", $"빌드 실패 (exit {build.ExitCode}):{Environment.NewLine}{tail}");
                }

                var property = await RunToCompletionAsync(dotnet, $"build {Quote(sourcePath)} -c Release -getProperty:TargetPath", workingDirectory, TimeSpan.FromSeconds(60), null, cancellationToken);
                var targetPath = property.Lines.Select(item => item.Trim()).LastOrDefault(item => item.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) ?? "";
                if (property.ExitCode != 0 || File.Exists(targetPath) == false)
                {
                    return ("", "", "", $"빌드 결과 TargetPath를 확인하지 못했습니다: {targetPath}");
                }

                var outputDirectory = Path.GetDirectoryName(targetPath);
                return (dotnet, JoinArguments(Quote(targetPath), definition.Arguments), string.IsNullOrWhiteSpace(outputDirectory) ? workingDirectory : outputDirectory, null);
            }

            var executablePath = Path.GetFullPath(definition.ExecutablePath, workingDirectory);
            if (File.Exists(executablePath) == false)
            {
                return ("", "", "", $"ExecutablePath를 찾을 수 없습니다: {executablePath}");
            }

            if (executablePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                return (dotnet, JoinArguments(Quote(executablePath), definition.Arguments), workingDirectory, null);
            }

            return (executablePath, definition.Arguments ?? "", workingDirectory, null);
        }

        private static async Task<(int ExitCode, List<string> Lines)> RunToCompletionAsync(string fileName, string arguments, string workingDirectory, TimeSpan timeout, Action<string>? onLine, CancellationToken cancellationToken)
        {
            var lines = new List<string>();
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            PrepareEnvironment(startInfo);
            startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            startInfo.Environment["DOTNET_NOLOGO"] = "1";
            startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

            using var process = new Process { StartInfo = startInfo };
            void Collect(string? line)
            {
                if (line == null)
                {
                    return;
                }

                lock (lines)
                {
                    lines.Add(line);
                }

                onLine?.Invoke(line);
            }

            process.OutputDataReceived += (_, e) => Collect(e.Data);
            process.ErrorDataReceived += (_, e) => Collect(e.Data);
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(timeoutSource.Token);
                process.WaitForExit();
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                lock (lines)
                {
                    lines.Add($"시간 초과({timeout.TotalSeconds}초)로 중단했습니다");
                }

                return (-1, lines);
            }

            return (process.ExitCode, lines);
        }

        private static void PrepareEnvironment(ProcessStartInfo startInfo)
        {
            foreach (var key in startInfo.Environment.Keys.ToList())
            {
                if (key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)
                    || inheritedVariablesToRemove.Contains(key, StringComparer.OrdinalIgnoreCase))
                {
                    startInfo.Environment.Remove(key);
                }
            }
        }

        private void AttachProcess(ApiServerRuntime runtime, Process process, bool ownsProcess)
        {
            var generation = runtime.Generation;
            runtime.Process = process;
            runtime.OwnsProcess = ownsProcess;
            runtime.Pid = process.Id;
            runtime.LastExitCode = null;
            try
            {
                process.EnableRaisingEvents = true;
                process.Exited += (_, _) => HandleProcessExit(runtime, generation, process);
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
            {
                logger.Debug(exception, "[{LogCategory}] {ServerID} 종료 이벤트 등록 불가, 주기 감시로 대체", "ApiServerSupervisor/AttachProcess", runtime.ServerID);
            }
        }

        private void HandleProcessExit(ApiServerRuntime runtime, int generation, Process process)
        {
            lock (runtime)
            {
                if (runtime.Generation != generation || ReferenceEquals(runtime.Process, process) == false)
                {
                    return;
                }

                int? exitCode = null;
                try
                {
                    exitCode = process.ExitCode;
                }
                catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException)
                {
                }

                runtime.Process = null;
                runtime.Pid = null;
                runtime.Ready = false;
                runtime.LastStatus = null;
                runtime.LastExitCode = exitCode;
                DeleteState(runtime.ServerID);

                if (runtime.StopRequested)
                {
                    runtime.Status = ServerStatuses.Stopped;
                    return;
                }

                var failed = exitCode != 0;
                runtime.Status = failed ? ServerStatuses.Failed : ServerStatuses.Stopped;
                runtime.LastError = exitCode == null ? "프로세스가 예기치 않게 종료됐습니다 (종료 코드 확인 불가)" : $"프로세스가 종료됐습니다 (exit {exitCode})";
                runtime.WriteConsole(GetServerLogPath(runtime.ServerID, "console.log"), "apibridge", runtime.LastError);
                logger.Warning("[{LogCategory}] {ServerID} {Message}", "ApiServerSupervisor/ProcessExit", runtime.ServerID, runtime.LastError);

                if (failed && isDisposed == false && runtime.IsStarting == false)
                {
                    ScheduleRestart(runtime, generation);
                }
            }
        }

        private void ScheduleRestart(ApiServerRuntime runtime, int generation)
        {
            var definition = ApiServerRegistry.Get(runtime.ServerID);
            if (definition == null || definition.Use == false || definition.IsProcessMode == false || definition.IsRestartOnFailure == false)
            {
                return;
            }

            var now = DateTimeOffset.Now;
            runtime.RestartTimes.RemoveAll(item => now - item > restartWindow);
            if (runtime.RestartTimes.Count >= definition.MaxRestartCount)
            {
                runtime.LastError = $"{restartWindow.TotalMinutes}분 안에 재시작 한도({definition.MaxRestartCount}회)를 넘어 자동 재시작을 멈췄습니다";
                logger.Error("[{LogCategory}] {ServerID} {Message}", "ApiServerSupervisor/ScheduleRestart", runtime.ServerID, runtime.LastError);
                return;
            }

            var delaySeconds = Math.Min(60, (int)Math.Pow(2, runtime.RestartTimes.Count + 1));
            runtime.RestartTimes.Add(now);
            runtime.RestartCount++;
            logger.Information("[{LogCategory}] {ServerID} {Delay}초 뒤 자동 재시작", "ApiServerSupervisor/ScheduleRestart", runtime.ServerID, delaySeconds);
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
                if (isDisposed == false && runtime.Generation == generation && runtime.StopRequested == false && runtime.IsProcessAlive() == false)
                {
                    await StartAsync(runtime.ServerID);
                }
            });
        }

        private void SaveState(ApiServerDefinition definition, ApiServerRuntime runtime, Process process)
        {
            try
            {
                Directory.CreateDirectory(ModuleConfiguration.StateBasePath);
                var state = new ApiServerProcessState
                {
                    ServerID = definition.ServerID,
                    Pid = process.Id,
                    ProcessStartTime = process.StartTime,
                    LaunchType = definition.LaunchType,
                    BaseUrl = definition.ResolvedBaseUrl,
                    StartedAt = runtime.StartedAt ?? DateTimeOffset.Now
                };

                File.WriteAllText(Path.Combine(ModuleConfiguration.StateBasePath, definition.ServerID + ".json"), JsonConvert.SerializeObject(state, Formatting.Indented));
            }
            catch (Exception exception)
            {
                logger.Warning(exception, "[{LogCategory}] {ServerID} 상태 파일 저장 오류", "ApiServerSupervisor/SaveState", definition.ServerID);
            }
        }

        private static void DeleteState(string serverID)
        {
            try
            {
                var filePath = Path.Combine(ModuleConfiguration.StateBasePath, serverID + ".json");
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
            }
            catch (IOException)
            {
            }
        }

        private static Process? TryGetMatchingProcess(int pid, DateTime processStartTime)
        {
            try
            {
                var process = Process.GetProcessById(pid);
                if (process.HasExited == false && (process.StartTime - processStartTime).Duration() <= processStartTolerance)
                {
                    return process;
                }

                process.Dispose();
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
            }

            return null;
        }

        private async Task<bool> IsReadyAsync(ApiServerDefinition definition, CancellationToken cancellationToken)
        {
            return (await GetReadyAsync(definition, cancellationToken)).Ready;
        }

        private async Task<bool> IsLiveAsync(ApiServerDefinition definition, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await SendAsync(definition, HttpMethod.Get, "/health/live", false, cancellationToken);
                return response.IsSuccessStatusCode;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                return false;
            }
        }

        private async Task<(bool Reachable, bool Ready, string? Phase)> GetReadyAsync(ApiServerDefinition definition, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await SendAsync(definition, HttpMethod.Get, "/health/ready", false, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    return (true, true, "running");
                }

                string? phase = null;
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken);
                    phase = TryParseObject(body)?["checks"]?.FirstOrDefault()?.Value<string>("description");
                }

                return (true, false, phase);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                return (false, false, null);
            }
        }

        private async Task<JObject?> GetAdminStatusAsync(ApiServerDefinition definition, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await SendAsync(definition, HttpMethod.Get, "/admin/status", true, cancellationToken);
                if (response.IsSuccessStatusCode == false)
                {
                    return null;
                }

                return TryParseObject(await response.Content.ReadAsStringAsync(cancellationToken));
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                return null;
            }
        }

        private async Task<(bool Success, string Message)> PostAdminAsync(ApiServerDefinition definition, string path, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await SendAsync(definition, HttpMethod.Post, path, true, cancellationToken);
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                var message = TryParseObject(body)?.Value<string>("message") ?? "";
                if (response.IsSuccessStatusCode)
                {
                    return (true, string.IsNullOrWhiteSpace(message) ? $"{path} 요청 완료" : message);
                }

                return (false, response.StatusCode == HttpStatusCode.Unauthorized
                    ? $"{path} 인증 실패(401). 서버 정의 AdminToken과 서버의 Admin:Token을 확인하세요"
                    : $"{path} 응답 {(int)response.StatusCode} {response.ReasonPhrase}");
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                return (false, $"{path} 요청 실패: {exception.Message}");
            }
        }

        private async Task<HttpResponseMessage> SendAsync(ApiServerDefinition definition, HttpMethod method, string path, bool includeAdminToken, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(method, BridgePathPolicy.CombineUrl(definition.ResolvedBaseUrl, path));
            if (includeAdminToken && string.IsNullOrEmpty(definition.AdminToken) == false)
            {
                request.Headers.TryAddWithoutValidation(BridgePathPolicy.AdminTokenHeaderName, definition.AdminToken);
            }

            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, ModuleConfiguration.HealthCheckTimeoutSeconds)));
            var client = httpClientFactory.CreateClient(ModuleConfiguration.ModuleID);
            return await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutSource.Token);
        }

        private static async Task<bool> WaitForExitAsync(Process process, TimeSpan timeout, CancellationToken cancellationToken)
        {
            return await WaitUntilAsync(() =>
            {
                try
                {
                    return Task.FromResult(process.HasExited);
                }
                catch (InvalidOperationException)
                {
                    return Task.FromResult(true);
                }
            }, timeout, cancellationToken);
        }

        private static async Task<bool> WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var deadline = DateTimeOffset.Now + timeout;
            while (true)
            {
                if (await condition())
                {
                    return true;
                }

                if (DateTimeOffset.Now >= deadline)
                {
                    return false;
                }

                await Task.Delay(250, cancellationToken);
            }
        }

        private static ServerOperationResult Fail(string serverID, string action, ApiServerRuntime runtime, string message)
        {
            runtime.LastError = message;
            return new ServerOperationResult { ServerID = serverID, Action = action, Success = false, Status = runtime.Status, Message = message };
        }

        private static JObject? TryParseObject(string text)
        {
            try
            {
                return string.IsNullOrWhiteSpace(text) ? null : JToken.Parse(text) as JObject;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static string JoinArguments(string first, string? rest)
        {
            return string.IsNullOrWhiteSpace(rest) ? first : first + " " + rest.Trim();
        }

        private static void SendSigterm(int pid)
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            try
            {
                _ = SysKill(pid, UnixSigterm);
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
            }
        }

        [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
        private static extern int SysKill(int pid, int signal);

        public void Dispose()
        {
            if (isDisposed)
            {
                return;
            }

            isDisposed = true;
            foreach (var runtime in runtimes.Values)
            {
                runtime.Dispose();
            }
        }
    }
}
