using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using agent.Entity;
using agent.Options;
using agent.Security;
using HandStack.Core.Helpers;
using Microsoft.Extensions.Options;
using Serilog;

namespace agent.Services
{
    public sealed partial class TargetProcessManager : ITargetProcessManager
    {
        private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new() { PropertyNameCaseInsensitive = true };
        private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };
        private static readonly TimeSpan SavedProcessStartTimeTolerance = TimeSpan.FromSeconds(2);

        private readonly IOptionsMonitor<AgentOptions> optionsMonitor;
        private readonly IHttpClientFactory httpClientFactory;
        private static readonly SemaphoreSlim syncLock = new(1, 1);
        private static readonly ConcurrentDictionary<string, ManagedProcessState> states = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<int, string> pidMap = new();
        private static readonly ConcurrentDictionary<int, CpuUsageSample> cpuSamples = new();
        private static readonly object loadSyncRoot = new();
        private static bool processStatesLoaded;

        public TargetProcessManager(
            IOptionsMonitor<AgentOptions> optionsMonitor,
            IHttpClientFactory httpClientFactory)
        {
            this.optionsMonitor = optionsMonitor;
            this.httpClientFactory = httpClientFactory;

            EnsureProcessStatesLoaded();
        }

        public IReadOnlyList<TargetProcessInfo> GetTargets()
        {
            var targets = optionsMonitor.CurrentValue.Targets;
            return targets
                .Where(target => string.IsNullOrWhiteSpace(target.TargetAckId) == false)
                .Select(target => new TargetProcessInfo
                {
                    Id = target.TargetAckId.Trim(),
                    Name = string.IsNullOrWhiteSpace(target.Name) == true ? target.TargetAckId.Trim() : target.Name.Trim(),
                    Description = target.Description ?? "",
                    ProcessName = target.ResolveProcessName(),
                    ExecutablePath = target.ExecutablePath ?? ""
                })
                .ToArray();
        }

        public bool TryGetTarget(string id, out TargetProcessOptions? target)
        {
            target = null;
            if (string.IsNullOrWhiteSpace(id) == true)
            {
                return false;
            }

            target = optionsMonitor.CurrentValue.Targets
                .FirstOrDefault(item => string.Equals(item.TargetAckId, id, StringComparison.OrdinalIgnoreCase) == true);

            return target is not null;
        }

        public async Task<TargetStatusResponse?> GetStatusAsync(string id, CancellationToken cancellationToken)
        {
            if (TryGetTarget(id, out var target) == false || target is null)
            {
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (target.UseCommandBridge == true)
            {
                var bridgeStatus = await GetStatusFromCommandBridgeAsync(target, cancellationToken);
                if (bridgeStatus is not null)
                {
                    return bridgeStatus;
                }
            }

            var state = GetOrCreateState(target.TargetAckId);
            Process? process;
            var processId = 0;

            lock (state.SyncRoot)
            {
                process = FindRunningProcess(target, state);
                if (process is not null)
                {
                    UpdateStateFromProcess(target.TargetAckId, state, process);
                    processId = process.Id;
                }
            }

            var response = new TargetStatusResponse
            {
                Id = target.TargetAckId,
                Name = string.IsNullOrWhiteSpace(target.Name) == true ? target.TargetAckId : target.Name
            };

            if (process is null)
            {
                if (await IsReachableByStatusProbeAsync(target, cancellationToken) == true)
                {
                    response.State = "Running";
                    return response;
                }

                response.State = "Stopped";
                return response;
            }

            response.State = "Running";
            response.Pid = processId;
            response.StartTime = SafeGetStartTime(process);
            if (response.StartTime.HasValue == true)
            {
                response.Uptime = DateTime.Now - response.StartTime.Value;
            }

            response.CpuPercent = CalculateCpuPercent(process);
            response.RamBytes = SafeGetWorkingSet(process);

            return response;
        }

        public async Task<TargetCommandResult> StartAsync(string id, CancellationToken cancellationToken)
        {
            if (TryGetTarget(id, out var target) == false || target is null)
            {
                return new TargetCommandResult
                {
                    Success = false,
                    ErrorCode = "target_not_found",
                    Message = $"대상 '{id}'을(를) 찾을 수 없습니다."
                };
            }

            if (target.UseCommandBridge == true)
            {
                return await ExecuteCommandViaBridgeAsync(target, "start", cancellationToken);
            }

            await syncLock.WaitAsync(cancellationToken);
            try
            {
                var state = GetOrCreateState(target.TargetAckId);
                Process? runningProcess;
                lock (state.SyncRoot)
                {
                    runningProcess = FindRunningProcess(target, state);
                }

                if (runningProcess is not null)
                {
                    return new TargetCommandResult
                    {
                        Success = false,
                        ErrorCode = "already_running",
                        Message = $"대상 '{target.TargetAckId}'은(는) 이미 실행 중입니다.",
                        Pid = runningProcess.Id
                    };
                }

                if (await IsReachableByStatusProbeAsync(target, cancellationToken) == true)
                {
                    return new TargetCommandResult
                    {
                        Success = false,
                        ErrorCode = "already_running",
                        Message = $"대상 '{target.TargetAckId}'은(는) 외부 실행 상태로 감지되었습니다."
                    };
                }

                var processStartInfo = BuildProcessStartInfo(target);
                var process = new Process
                {
                    StartInfo = processStartInfo,
                    EnableRaisingEvents = true
                };

                process.Exited += HandleProcessExited;
                process.OutputDataReceived += (sender, eventArgs) =>
                {
                    if (string.IsNullOrWhiteSpace(eventArgs.Data) == false)
                    {
                        Log.Information("[{TargetId}] {Message}", target.TargetAckId, eventArgs.Data);
                    }
                };
                process.ErrorDataReceived += (sender, eventArgs) =>
                {
                    if (string.IsNullOrWhiteSpace(eventArgs.Data) == false)
                    {
                        Log.Error("[{TargetId}] {Message}", target.TargetAckId, eventArgs.Data);
                    }
                };

                if (process.Start() == false)
                {
                    return new TargetCommandResult
                    {
                        Success = false,
                        ErrorCode = "start_failed",
                        Message = $"대상 '{target.TargetAckId}' 시작에 실패했습니다."
                    };
                }

                if (processStartInfo.RedirectStandardOutput == true)
                {
                    process.BeginOutputReadLine();
                }

                if (processStartInfo.RedirectStandardError == true)
                {
                    process.BeginErrorReadLine();
                }

                lock (state.SyncRoot)
                {
                    ReplaceStateProcess(state, process);
                    state.LastPid = process.Id;
                    state.LastStartTime = SafeGetStartTime(process) ?? DateTime.Now;
                    state.LastExitCode = null;
                    state.LastExitTime = null;

                    pidMap[process.Id] = target.TargetAckId;
                    cpuSamples.TryRemove(process.Id, out _);
                }

                SaveProcessState(target.TargetAckId, state);

                return new TargetCommandResult
                {
                    Success = true,
                    Message = $"대상 '{target.TargetAckId}'이(가) 시작되었습니다.",
                    Pid = process.Id
                };
            }
            catch (Exception exception)
            {
                Log.Error(exception, "대상 시작 실패: {TargetId}", target.TargetAckId);
                return new TargetCommandResult
                {
                    Success = false,
                    ErrorCode = "start_exception",
                    Message = exception.Message
                };
            }
            finally
            {
                syncLock.Release();
            }
        }

        public async Task<TargetCommandResult> StopAsync(string id, CancellationToken cancellationToken)
        {
            if (TryGetTarget(id, out var target) == false || target is null)
            {
                return new TargetCommandResult
                {
                    Success = false,
                    ErrorCode = "target_not_found",
                    Message = $"대상 '{id}'을(를) 찾을 수 없습니다."
                };
            }

            if (target.UseCommandBridge == true)
            {
                return await ExecuteCommandViaBridgeAsync(target, "stop", cancellationToken);
            }

            await syncLock.WaitAsync(cancellationToken);
            try
            {
                var state = GetOrCreateState(target.TargetAckId);
                Process? process;

                lock (state.SyncRoot)
                {
                    process = FindRunningProcess(target, state);
                }

                if (process is null)
                {
                    if (await IsReachableByStatusProbeAsync(target, cancellationToken) == true)
                    {
                        return new TargetCommandResult
                        {
                            Success = false,
                            ErrorCode = "external_target_control_not_supported",
                            Message = $"대상 '{target.TargetAckId}'은(는) 외부 실행 상태로 감지되어 컨테이너에서 중지할 수 없습니다."
                        };
                    }

                    return new TargetCommandResult
                    {
                        Success = false,
                        ErrorCode = "already_stopped",
                        Message = $"대상 '{target.TargetAckId}'은(는) 이미 중지되어 있습니다."
                    };
                }

                var processId = process.Id;
                var timeoutSeconds = target.StopTimeoutSeconds <= 0 ? 20 : target.StopTimeoutSeconds;
                var timeout = TimeSpan.FromSeconds(timeoutSeconds);
                await RequestGracefulStopAsync(target, process, timeout, cancellationToken);
                var (Stopped, ExitCode) = await StopProcessAsync(process, timeout, target.KillEntireProcessTree, cancellationToken);

                lock (state.SyncRoot)
                {
                    state.Process = null;
                    state.LastPid = process.Id;
                    state.LastExitCode = ExitCode;
                    state.LastExitTime = DateTime.Now;
                    pidMap.TryRemove(process.Id, out _);
                    cpuSamples.TryRemove(process.Id, out _);
                }

                SaveProcessState(target.TargetAckId, state);
                ReleaseProcess(process);

                if (Stopped == true)
                {
                    return new TargetCommandResult
                    {
                        Success = true,
                        Message = $"대상 '{target.TargetAckId}'이(가) 중지되었습니다.",
                        Pid = processId
                    };
                }

                return new TargetCommandResult
                {
                    Success = false,
                    ErrorCode = "stop_timeout",
                    Message = $"대상 '{target.TargetAckId}'을(를) {timeoutSeconds}초 내에 중지하지 못했습니다.",
                    Pid = processId
                };
            }
            catch (Exception exception)
            {
                Log.Error(exception, "대상 중지 실패: {TargetId}", target.TargetAckId);
                return new TargetCommandResult
                {
                    Success = false,
                    ErrorCode = "stop_exception",
                    Message = exception.Message
                };
            }
            finally
            {
                syncLock.Release();
            }
        }

        public async Task<TargetCommandResult> RestartAsync(string id, CancellationToken cancellationToken)
        {
            if (TryGetTarget(id, out var target) == false || target is null)
            {
                return new TargetCommandResult
                {
                    Success = false,
                    ErrorCode = "target_not_found",
                    Message = $"대상 '{id}'을(를) 찾을 수 없습니다."
                };
            }

            if (target.UseCommandBridge == true)
            {
                return await ExecuteCommandViaBridgeAsync(target, "restart", cancellationToken);
            }

            var stopResult = await StopAsync(id, cancellationToken);
            if (stopResult.Success == false && string.Equals(stopResult.ErrorCode, "already_stopped", StringComparison.Ordinal) == false)
            {
                return stopResult;
            }

            return await StartAsync(id, cancellationToken);
        }

        internal static string ResolveWorkingDirectory(TargetProcessOptions target)
        {
            var workingDirectory = target.WorkingDirectory?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(workingDirectory) == false)
            {
                return ResolvePath(workingDirectory);
            }

            if (string.IsNullOrWhiteSpace(target.ExecutablePath) == false && IsPathLike(target.ExecutablePath) == true)
            {
                var executablePath = ResolvePath(target.ExecutablePath);
                var executableDirectory = Path.GetDirectoryName(executablePath);
                if (string.IsNullOrWhiteSpace(executableDirectory) == false)
                {
                    return executableDirectory;
                }
            }

            return AppContext.BaseDirectory;
        }

        internal static string ResolvePath(string path, string basePath)
        {
            basePath = ExpandPathVariables(basePath ?? "");
            if (string.IsNullOrWhiteSpace(basePath) == true)
            {
                basePath = AppContext.BaseDirectory;
            }

            basePath = Path.GetFullPath(basePath);
            path = ExpandPathVariables(path ?? "");
            if (string.IsNullOrWhiteSpace(path) == true)
            {
                return basePath;
            }

            if (Path.IsPathRooted(path) == true)
            {
                return Path.GetFullPath(path);
            }

            return Path.GetFullPath(path, basePath);
        }

        private void EnsureProcessStatesLoaded()
        {
            if (processStatesLoaded == true)
            {
                return;
            }

            lock (loadSyncRoot)
            {
                if (processStatesLoaded == true)
                {
                    return;
                }

                LoadProcessStates();
                processStatesLoaded = true;
            }
        }

        private async Task<TargetStatusResponse?> GetStatusFromCommandBridgeAsync(TargetProcessOptions target, CancellationToken cancellationToken)
        {
            if (TryCreateCommandBridgeRequest(
                target,
                HttpMethod.Get,
                $"bridge/targets/{Uri.EscapeDataString(target.TargetAckId)}/status",
                out var request,
                out var timeout,
                out var configError) == false)
            {
                Log.Warning("명령 브리지 설정 오류. 대상ID={TargetId}, 메시지={Message}", target.TargetAckId, configError?.Message ?? "구성 오류");
                return null;
            }

            using (request)
            using (var timeoutTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutTokenSource.CancelAfter(timeout);

                try
                {
                    var client = httpClientFactory.CreateClient();
                    client.Timeout = Timeout.InfiniteTimeSpan;

                    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutTokenSource.Token);
                    var payload = await response.Content.ReadAsStringAsync(timeoutTokenSource.Token);

                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        return null;
                    }

                    if (response.IsSuccessStatusCode == false)
                    {
                        Log.Warning("명령 브리지 상태 조회 실패. 대상ID={TargetId}, 상태코드={StatusCode}", target.TargetAckId, (int)response.StatusCode);
                        return null;
                    }

                    var status = TryDeserializeJson<TargetStatusResponse>(payload);
                    if (status is null)
                    {
                        Log.Warning("명령 브리지 상태 응답 파싱 실패. 대상ID={TargetId}", target.TargetAckId);
                        return null;
                    }

                    if (string.IsNullOrWhiteSpace(status.Id) == true)
                    {
                        status.Id = target.TargetAckId;
                    }

                    if (string.IsNullOrWhiteSpace(status.Name) == true)
                    {
                        status.Name = string.IsNullOrWhiteSpace(target.Name) == true ? target.TargetAckId : target.Name;
                    }

                    return status;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
                {
                    Log.Warning("명령 브리지 상태 조회 시간 초과. 대상ID={TargetId}", target.TargetAckId);
                    return null;
                }
                catch (Exception exception)
                {
                    Log.Warning(exception, "명령 브리지 상태 조회 예외. 대상ID={TargetId}", target.TargetAckId);
                    return null;
                }
            }
        }

        private async Task<TargetCommandResult> ExecuteCommandViaBridgeAsync(TargetProcessOptions target, string command, CancellationToken cancellationToken)
        {
            if (TryCreateCommandBridgeRequest(
                target,
                HttpMethod.Post,
                $"bridge/targets/{Uri.EscapeDataString(target.TargetAckId)}/{command}",
                out var request,
                out var timeout,
                out var configError) == false)
            {
                return configError ?? BuildBridgeNotConfiguredResult(target, "명령 브리지 설정이 올바르지 않습니다.");
            }

            using (request)
            using (var timeoutTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutTokenSource.CancelAfter(timeout);

                try
                {
                    var client = httpClientFactory.CreateClient();
                    client.Timeout = Timeout.InfiniteTimeSpan;

                    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutTokenSource.Token);
                    var payload = await response.Content.ReadAsStringAsync(timeoutTokenSource.Token);

                    var bridgeResult = TryDeserializeJson<TargetCommandResult>(payload);
                    if (bridgeResult is not null &&
                        (bridgeResult.Success == true ||
                         bridgeResult.Pid.HasValue == true ||
                         string.IsNullOrWhiteSpace(bridgeResult.ErrorCode) == false ||
                         string.IsNullOrWhiteSpace(bridgeResult.Message) == false))
                    {
                        return bridgeResult;
                    }

                    if (response.IsSuccessStatusCode == true)
                    {
                        return new TargetCommandResult
                        {
                            Success = true,
                            Message = $"명령 브리지에서 '{target.TargetAckId}' 대상의 '{command}' 작업을 완료했습니다."
                        };
                    }

                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        return new TargetCommandResult
                        {
                            Success = false,
                            ErrorCode = "target_not_found",
                            Message = $"대상 '{target.TargetAckId}'을(를) 찾을 수 없습니다."
                        };
                    }

                    return new TargetCommandResult
                    {
                        Success = false,
                        ErrorCode = "bridge_http_error",
                        Message = $"명령 브리지 요청 실패: HTTP {(int)response.StatusCode}"
                    };
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
                {
                    return new TargetCommandResult
                    {
                        Success = false,
                        ErrorCode = "bridge_timeout",
                        Message = "명령 브리지 요청이 시간 초과되었습니다."
                    };
                }
                catch (Exception exception)
                {
                    Log.Warning(exception, "명령 브리지 호출 예외. 대상ID={TargetId}, 명령={Command}", target.TargetAckId, command);
                    return new TargetCommandResult
                    {
                        Success = false,
                        ErrorCode = "bridge_unreachable",
                        Message = "명령 브리지에 연결할 수 없습니다."
                    };
                }
            }
        }

        private static bool TryCreateCommandBridgeRequest(
            TargetProcessOptions target,
            HttpMethod method,
            string relativePath,
            out HttpRequestMessage request,
            out TimeSpan timeout,
            out TargetCommandResult? error)
        {
            request = null!;
            timeout = TimeSpan.Zero;
            error = null;

            var bridgeUrl = target.CommandBridgeUrl?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(bridgeUrl) == true)
            {
                error = BuildBridgeNotConfiguredResult(target, "명령 브리지 URL이 비어 있습니다.");
                return false;
            }

            if (Uri.TryCreate(bridgeUrl, UriKind.Absolute, out var baseUri) == false)
            {
                error = BuildBridgeNotConfiguredResult(target, "명령 브리지 URL 형식이 올바르지 않습니다.");
                return false;
            }

            if (baseUri.AbsoluteUri.EndsWith('/') == false)
            {
                baseUri = new Uri(baseUri.AbsoluteUri + "/", UriKind.Absolute);
            }

            var requestUri = new Uri(baseUri, relativePath.TrimStart('/'));
            request = new HttpRequestMessage(method, requestUri);

            var headerName = string.IsNullOrWhiteSpace(target.CommandBridgeHeaderName) == true
                ? "X-Bridge-Key"
                : target.CommandBridgeHeaderName.Trim();
            var headerValue = target.CommandBridgeKey?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(headerValue) == true)
            {
                request.Dispose();
                request = null!;
                error = BuildBridgeNotConfiguredResult(target, "명령 브리지 인증 키가 비어 있습니다.");
                return false;
            }

            request.Headers.Remove(headerName);
            request.Headers.TryAddWithoutValidation(headerName, headerValue);

            var timeoutSeconds = target.CommandBridgeTimeoutSeconds <= 0 ? 5 : target.CommandBridgeTimeoutSeconds;
            timeout = TimeSpan.FromSeconds(timeoutSeconds);
            return true;
        }

        private static TargetCommandResult BuildBridgeNotConfiguredResult(TargetProcessOptions target, string message)
        {
            return new TargetCommandResult
            {
                Success = false,
                ErrorCode = "bridge_not_configured",
                Message = $"대상 '{target.TargetAckId}' 명령 브리지 설정 오류: {message}"
            };
        }

        private static T? TryDeserializeJson<T>(string payload)
            where T : class
        {
            if (string.IsNullOrWhiteSpace(payload) == true)
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<T>(payload, CaseInsensitiveJsonOptions);
            }
            catch
            {
                return null;
            }
        }

        internal static bool IsPathLike(string executablePath)
        {
            return executablePath.Contains(Path.DirectorySeparatorChar)
                || executablePath.Contains(Path.AltDirectorySeparatorChar)
                || executablePath.Contains(':')
                || executablePath.StartsWith('.');
        }

        internal static string ResolvePath(string path)
        {
            path = ExpandPathVariables(path);
            if (string.IsNullOrWhiteSpace(path) == true)
            {
                return AppContext.BaseDirectory;
            }

            if (Path.IsPathRooted(path) == true)
            {
                return Path.GetFullPath(path);
            }

            return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
        }

        internal static string ExpandPathVariables(string path)
        {
            List<string> unresolvedNames = [];
            var expandedPath = EnvironmentVariableHelper.Expand(path, unresolvedNames);
            if (unresolvedNames.Count > 0)
            {
                Log.Warning("환경변수 치환 실패: {UnresolvedNames} 값이 없거나 비어 있어 원문을 유지합니다. 원본 경로: {OriginalPath}", string.Join(", ", unresolvedNames), path);
            }

            return expandedPath;
        }

        private static ProcessStartInfo BuildProcessStartInfo(TargetProcessOptions target)
        {
            if (string.IsNullOrWhiteSpace(target.ExecutablePath) == true)
            {
                throw new InvalidOperationException($"대상 '{target.TargetAckId}'의 실행 파일 경로가 비어 있습니다.");
            }

            var executablePath = target.ExecutablePath.Trim();
            if (IsPathLike(executablePath) == true)
            {
                executablePath = ResolvePath(executablePath);
                if (System.IO.File.Exists(executablePath) == false)
                {
                    throw new FileNotFoundException($"대상 '{target.TargetAckId}' 실행 파일을 찾을 수 없습니다.", executablePath);
                }
            }

            var workingDirectory = string.IsNullOrWhiteSpace(target.WorkingDirectory) == true
                ? (IsPathLike(executablePath) == true ? Path.GetDirectoryName(executablePath) ?? AppContext.BaseDirectory : AppContext.BaseDirectory)
                : ResolvePath(target.WorkingDirectory);

            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = target.Arguments ?? "",
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (var item in target.EnvironmentVariables)
            {
                startInfo.Environment[item.Key] = item.Value;
            }

            return startInfo;
        }

        private Process? FindRunningProcess(TargetProcessOptions target, ManagedProcessState state)
        {
            if (state.Process is not null && IsRunning(state.Process) == true)
            {
                return state.Process;
            }

            var savedProcess = TryAttachSavedProcess(target, state);
            if (savedProcess is not null)
            {
                return savedProcess;
            }

            var processName = target.ResolveProcessName();
            if (string.IsNullOrWhiteSpace(processName) == true)
            {
                return null;
            }

            var processes = Process.GetProcessesByName(processName);
            if (processes.Length == 0)
            {
                return null;
            }

            var normalizedTargetPath = "";
            if (string.IsNullOrWhiteSpace(target.ExecutablePath) == false && IsPathLike(target.ExecutablePath) == true)
            {
                normalizedTargetPath = ResolvePath(target.ExecutablePath);
            }

            Process? matchedProcess = null;
            try
            {
                foreach (var process in processes)
                {
                    if (IsRunning(process) == false)
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(normalizedTargetPath) == false)
                    {
                        var processPath = TryGetProcessPath(process);
                        if (string.IsNullOrWhiteSpace(processPath) == true)
                        {
                            continue;
                        }

                        if (string.Equals(Path.GetFullPath(processPath), normalizedTargetPath, StringComparison.OrdinalIgnoreCase) == false)
                        {
                            continue;
                        }
                    }

                    matchedProcess = process;
                    break;
                }
            }
            finally
            {
                foreach (var process in processes)
                {
                    if (ReferenceEquals(process, matchedProcess) == false)
                    {
                        process.Dispose();
                    }
                }
            }

            if (matchedProcess is null)
            {
                return null;
            }

            ReplaceStateProcess(state, matchedProcess);
            state.LastPid = matchedProcess.Id;
            state.LastStartTime = SafeGetStartTime(matchedProcess);
            AttachProcessTracking(target.TargetAckId, matchedProcess);
            SaveProcessState(target.TargetAckId, state);
            return matchedProcess;
        }

        private void ReplaceStateProcess(ManagedProcessState state, Process process)
        {
            var previous = state.Process;
            state.Process = process;
            if (previous is not null && ReferenceEquals(previous, process) == false)
            {
                ReleaseProcess(previous);
            }
        }

        private void ReleaseProcess(Process process)
        {
            try
            {
                process.Exited -= HandleProcessExited;
                process.Dispose();
            }
            catch (Exception exception)
            {
                Log.Debug(exception, "프로세스 핸들 해제 실패");
            }
        }

        private Process? TryAttachSavedProcess(TargetProcessOptions target, ManagedProcessState state)
        {
            if (state.LastPid.HasValue == false)
            {
                return null;
            }

            var process = TryGetProcessByPid(state.LastPid.Value);
            if (process is null)
            {
                return null;
            }

            if (IsRunning(process) == false)
            {
                process.Dispose();
                return null;
            }

            var mismatchReason = GetSavedProcessMismatchReason(target, state, process);
            if (string.IsNullOrEmpty(mismatchReason) == false)
            {
                Log.Warning("저장된 PID의 프로세스를 대상으로 인정하지 않습니다. 대상ID={TargetId}, PID={Pid}, 사유={Reason}", target.TargetAckId, process.Id, mismatchReason);
                process.Dispose();
                state.LastPid = null;
                state.LastStartTime = null;
                SaveProcessState(target.TargetAckId, state);
                return null;
            }

            ReplaceStateProcess(state, process);
            AttachProcessTracking(target.TargetAckId, process);
            return process;
        }

        private string GetSavedProcessMismatchReason(TargetProcessOptions target, ManagedProcessState state, Process process)
        {
            if (state.LastStartTime.HasValue == false)
            {
                return "저장된 시작 시각 없음";
            }

            var actualStartTime = SafeGetStartTime(process);
            if (actualStartTime.HasValue == false)
            {
                return "프로세스 시작 시각 확인 불가";
            }

            var startTimeGap = (actualStartTime.Value.ToUniversalTime() - state.LastStartTime.Value.ToUniversalTime()).Duration();
            if (startTimeGap > SavedProcessStartTimeTolerance)
            {
                return $"시작 시각 불일치(저장 {state.LastStartTime.Value:O}, 실제 {actualStartTime.Value:O})";
            }

            if (string.IsNullOrWhiteSpace(target.ExecutablePath) == false && IsPathLike(target.ExecutablePath) == true)
            {
                var processPath = TryGetProcessPath(process);
                if (string.IsNullOrWhiteSpace(processPath) == true)
                {
                    return "프로세스 실행 파일 경로 확인 불가";
                }

                if (string.Equals(Path.GetFullPath(processPath), ResolvePath(target.ExecutablePath), StringComparison.OrdinalIgnoreCase) == false)
                {
                    return $"실행 파일 경로 불일치({processPath})";
                }

                return "";
            }

            var processName = target.ResolveProcessName();
            if (string.IsNullOrWhiteSpace(processName) == true)
            {
                return "대상 프로세스 이름 설정 없음";
            }

            if (string.Equals(process.ProcessName, processName, StringComparison.OrdinalIgnoreCase) == false)
            {
                return $"프로세스 이름 불일치({process.ProcessName})";
            }

            return "";
        }

        private async Task<bool> IsReachableByStatusProbeAsync(TargetProcessOptions target, CancellationToken cancellationToken)
        {
            if (target.UseStatusProbeWhenProcessNotFound == false)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(target.StatusProbeUrl) == true)
            {
                return false;
            }

            var timeoutSeconds = target.StatusProbeTimeoutSeconds <= 0 ? 3 : target.StatusProbeTimeoutSeconds;
            using var request = new HttpRequestMessage(HttpMethod.Get, target.StatusProbeUrl.Trim());
            using var timeoutTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutTokenSource.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            try
            {
                var client = httpClientFactory.CreateClient();
                client.Timeout = Timeout.InfiniteTimeSpan;

                using (await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutTokenSource.Token))
                {
                    return true;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
            {
                return false;
            }
            catch (Exception exception)
            {
                Log.Debug(exception, "상태 프로브 요청 실패: {TargetId}/{Url}", target.TargetAckId, target.StatusProbeUrl);
                return false;
            }
        }

        private void AttachProcessTracking(string targetAckId, Process process)
        {
            try
            {
                process.EnableRaisingEvents = true;
                process.Exited -= HandleProcessExited;
                process.Exited += HandleProcessExited;
                pidMap[process.Id] = targetAckId;
            }
            catch (Exception exception)
            {
                Log.Debug(exception, "프로세스 추적 연결 실패: {TargetId}/{Pid}", targetAckId, process.Id);
            }
        }

        private async Task RequestGracefulStopAsync(TargetProcessOptions target, Process process, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var hostAccessId = HostAccessKey.Resolve(target.HostAccessID);
            if (string.IsNullOrWhiteSpace(hostAccessId) == true || IsRunning(process) == false)
            {
                return;
            }

            var port = ResolveAckPort(target);
            var stopUrl = $"http://127.0.0.1:{port}/stop?hostAccessID={Uri.EscapeDataString(hostAccessId)}";
            try
            {
                var client = httpClientFactory.CreateClient("ack-runtime");
                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                using var response = await client.GetAsync(stopUrl, requestTimeout.Token);
                if (response.IsSuccessStatusCode == false)
                {
                    Log.Warning("정상 종료 요청이 거부되어 강제 종료로 진행합니다. 대상ID={TargetId}, 포트={Port}, HTTP={StatusCode}", target.TargetAckId, port, (int)response.StatusCode);
                    return;
                }
            }
            catch (Exception exception) when (cancellationToken.IsCancellationRequested == false)
            {
                Log.Warning(exception, "정상 종료 요청에 실패해 강제 종료로 진행합니다. 대상ID={TargetId}, 포트={Port}", target.TargetAckId, port);
                return;
            }

            if (await WaitForExitAsync(process, timeout, cancellationToken) == true)
            {
                Log.Information("정상 종료 요청으로 대상이 종료되었습니다. 대상ID={TargetId}, PID={Pid}", target.TargetAckId, process.Id);
            }
            else
            {
                Log.Warning("정상 종료 요청 후 {Seconds}초 안에 종료되지 않아 강제 종료합니다. 대상ID={TargetId}, PID={Pid}", timeout.TotalSeconds, target.TargetAckId, process.Id);
            }
        }

        private static int ResolveAckPort(TargetProcessOptions target)
        {
            if (string.IsNullOrWhiteSpace(target.Arguments) == false)
            {
                var match = AckPortRegex().Match(target.Arguments);
                if (match.Success == true && int.TryParse(match.Groups["port"].Value, out var argumentPort) == true)
                {
                    return argumentPort;
                }
            }

            if (Uri.TryCreate(target.StatusProbeUrl?.Trim(), UriKind.Absolute, out var probeUri) == true && probeUri.Port > 0)
            {
                return probeUri.Port;
            }

            return 8421;
        }

        [GeneratedRegex(@"--port(?:=|\s+)(?<port>\d{2,5})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex AckPortRegex();

        private static async Task<(bool Stopped, int? ExitCode)> StopProcessAsync(Process process, TimeSpan timeout, bool killEntireProcessTree, CancellationToken cancellationToken)
        {
            if (IsRunning(process) == false)
            {
                return (true, TryGetExitCode(process));
            }

            try
            {
                if (OperatingSystem.IsWindows() == true)
                {
                    try
                    {
                        if (process.CloseMainWindow() == true)
                        {
                            if (await WaitForExitAsync(process, timeout, cancellationToken) == true)
                            {
                                return (true, TryGetExitCode(process));
                            }
                        }
                    }
                    catch
                    {
                    }
                }

                process.Kill(killEntireProcessTree);
                if (await WaitForExitAsync(process, timeout, cancellationToken) == true)
                {
                    return (true, TryGetExitCode(process));
                }
            }
            catch (InvalidOperationException)
            {
                return (true, TryGetExitCode(process));
            }
            catch (Exception exception)
            {
                Log.Error(exception, "프로세스 중지 실패. PID={Pid}", process.Id);
            }

            return (false, TryGetExitCode(process));
        }

        private static async Task<bool> WaitForExitAsync(Process process, TimeSpan timeout, CancellationToken cancellationToken)
        {
            using var timeoutTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutTokenSource.CancelAfter(timeout);

            try
            {
                await process.WaitForExitAsync(timeoutTokenSource.Token);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
            {
                return IsRunning(process) == false;
            }
        }

        private static Process? TryGetProcessByPid(int pid)
        {
            try
            {
                return Process.GetProcessById(pid);
            }
            catch
            {
                return null;
            }
        }

        private static string TryGetProcessPath(Process process)
        {
            try
            {
                return process.MainModule?.FileName ?? "";
            }
            catch
            {
                return "";
            }
        }

        private static bool IsRunning(Process process)
        {
            try
            {
                return process.HasExited == false;
            }
            catch
            {
                return false;
            }
        }

        private static int? TryGetExitCode(Process process)
        {
            try
            {
                return process.HasExited == true ? process.ExitCode : null;
            }
            catch
            {
                return null;
            }
        }

        private static DateTime? SafeGetStartTime(Process process)
        {
            try
            {
                return process.StartTime;
            }
            catch
            {
                return null;
            }
        }

        private static long? SafeGetWorkingSet(Process process)
        {
            try
            {
                return process.WorkingSet64;
            }
            catch
            {
                return null;
            }
        }

        private static void UpdateStateFromProcess(string targetAckId, ManagedProcessState state, Process process)
        {
            state.TargetId = targetAckId;
            state.LastPid = process.Id;
            state.LastStartTime = SafeGetStartTime(process);
            pidMap[process.Id] = targetAckId;
        }

        private static double? CalculateCpuPercent(Process process)
        {
            try
            {
                var pid = process.Id;
                var sample = new CpuUsageSample
                {
                    SampledAt = DateTime.Now,
                    TotalProcessorTime = process.TotalProcessorTime
                };

                if (cpuSamples.TryGetValue(pid, out var previous) == false)
                {
                    cpuSamples[pid] = sample;
                    return null;
                }

                cpuSamples[pid] = sample;

                var elapsedCpu = sample.TotalProcessorTime - previous.TotalProcessorTime;
                var elapsedWall = sample.SampledAt - previous.SampledAt;

                if (elapsedWall.TotalMilliseconds <= 0)
                {
                    return 0;
                }

                var cpu = elapsedCpu.TotalMilliseconds / (Environment.ProcessorCount * elapsedWall.TotalMilliseconds) * 100D;
                if (cpu < 0)
                {
                    cpu = 0;
                }

                return Math.Round(cpu, 2, MidpointRounding.AwayFromZero);
            }
            catch
            {
                return null;
            }
        }

        private void HandleProcessExited(object? sender, EventArgs eventArgs)
        {
            if (sender is not Process process)
            {
                return;
            }

            int processId;
            try
            {
                processId = process.Id;
            }
            catch (InvalidOperationException)
            {
                return;
            }

            if (pidMap.TryRemove(processId, out var targetAckId) == false)
            {
                return;
            }

            var state = GetOrCreateState(targetAckId);
            lock (state.SyncRoot)
            {
                state.Process = null;
                state.TargetId = targetAckId;
                state.LastPid = processId;
                state.LastExitCode = TryGetExitCode(process);
                state.LastExitTime = DateTime.Now;
                cpuSamples.TryRemove(processId, out _);
            }

            SaveProcessState(targetAckId, state);
            Log.Information("대상 프로세스가 종료되었습니다. 대상ID={TargetId}, PID={Pid}, 종료코드={ExitCode}", targetAckId, processId, state.LastExitCode);
        }

        private void LoadProcessStates()
        {
            try
            {
                var stateDirectoryPath = ResolvePath(optionsMonitor.CurrentValue.StateDirectoryPath);
                if (Directory.Exists(stateDirectoryPath) == false)
                {
                    return;
                }

                foreach (var filePath in Directory.GetFiles(stateDirectoryPath, "*.json", SearchOption.TopDirectoryOnly))
                {
                    var payload = System.IO.File.ReadAllText(filePath);
                    var snapshot = JsonSerializer.Deserialize<ManagedProcessSnapshot>(payload);
                    if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.TargetId) == true)
                    {
                        continue;
                    }

                    if (TryGetTarget(snapshot.TargetId, out var target) == false || target is null)
                    {
                        continue;
                    }

                    var state = GetOrCreateState(snapshot.TargetId);
                    lock (state.SyncRoot)
                    {
                        state.TargetId = snapshot.TargetId;
                        state.LastPid = snapshot.LastPid;
                        state.LastStartTime = snapshot.LastStartTime;
                        state.LastExitCode = snapshot.LastExitCode;
                        state.LastExitTime = snapshot.LastExitTime;

                        TryAttachSavedProcess(target, state);
                    }
                }
            }
            catch (Exception exception)
            {
                Log.Error(exception, "프로세스 상태 로드에 실패했습니다.");
            }
        }

        private void SaveProcessState(string targetAckId, ManagedProcessState state)
        {
            try
            {
                var stateDirectoryPath = ResolvePath(optionsMonitor.CurrentValue.StateDirectoryPath);
                Directory.CreateDirectory(stateDirectoryPath);

                var snapshot = new ManagedProcessSnapshot
                {
                    TargetId = targetAckId,
                    LastPid = state.LastPid,
                    LastStartTime = state.LastStartTime,
                    LastExitCode = state.LastExitCode,
                    LastExitTime = state.LastExitTime
                };

                var filePath = Path.Combine(stateDirectoryPath, $"{targetAckId}.json");
                var payload = JsonSerializer.Serialize(snapshot, IndentedJsonOptions);

                System.IO.File.WriteAllText(filePath, payload);
            }
            catch (Exception exception)
            {
                Log.Error(exception, "프로세스 상태 저장에 실패했습니다. 대상ID={TargetId}", targetAckId);
            }
        }

        private static ManagedProcessState GetOrCreateState(string targetAckId)
        {
            return states.GetOrAdd(targetAckId, key => new ManagedProcessState
            {
                TargetId = key
            });
        }

        private sealed class ManagedProcessState
        {
            public object SyncRoot { get; } = new object();

            public string TargetId { get; set; } = "";

            public Process? Process { get; set; }

            public int? LastPid { get; set; }

            public DateTime? LastStartTime { get; set; }

            public int? LastExitCode { get; set; }

            public DateTime? LastExitTime { get; set; }
        }

        private sealed class ManagedProcessSnapshot
        {
            public string TargetId { get; set; } = "";

            public int? LastPid { get; set; }

            public DateTime? LastStartTime { get; set; }

            public int? LastExitCode { get; set; }

            public DateTime? LastExitTime { get; set; }
        }

        private sealed class CpuUsageSample
        {
            public TimeSpan TotalProcessorTime { get; set; }

            public DateTime SampledAt { get; set; }
        }
    }
}

