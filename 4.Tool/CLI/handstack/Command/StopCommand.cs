using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

using HandStack.Core.ExtensionMethod;
using HandStack.Core.Helpers;

using Serilog;

namespace handstack
{
    internal static partial class StopCommand
    {
        private const int KillWaitMilliseconds = 10000;

        public static void Register(RootCommand rootCommand, HandstackCommandContext context)
        {
            var optionPort = context.OptionPort;
            var optionProcessID = context.OptionProcessID;
            var optionAll = new Option<bool>("--all") { Description = "실행 중인 모든 ack 프로세스(ack, dotnet ack.dll)를 종료합니다. --pid, --port 와 함께 사용할 수 없습니다" };

            var subCommandStop = new Command("stop", "ack 프로그램을 종료합니다. --pid, --port, --all 중 하나를 지정해야 하며 대상은 ack 프로세스로 제한됩니다") {
                optionProcessID, optionPort, optionAll
            };

            subCommandStop.SetAction((parseResult) => CommandExit.Run("stop", () =>
            {
                var pid = parseResult.GetValue(optionProcessID) ?? 0;
                var port = parseResult.GetValue(optionPort) ?? 0;
                var all = parseResult.GetValue(optionAll);

                var selectorCount = (pid > 0 ? 1 : 0) + (port > 0 ? 1 : 0) + (all == true ? 1 : 0);
                if (selectorCount != 1)
                {
                    Log.Error("stop 은 --pid, --port, --all 중 하나만 지정해야 합니다. 예) handstack stop --port=8421");
                    return CommandExit.Failure;
                }

                var ackProcesses = FindAckProcesses();
                var targets = new List<Process>();
                if (all == true)
                {
                    targets.AddRange(ackProcesses);
                }
                else if (pid > 0)
                {
                    var target = ackProcesses.FirstOrDefault(process => process.Id == pid);
                    if (target == null)
                    {
                        if (IsProcessRunning(pid) == true)
                        {
                            Log.Error($"ProcessID:{pid} 는 ack 프로세스가 아니어서 종료하지 않습니다");
                            return CommandExit.Failure;
                        }

                        Log.Information($"ProcessID:{pid} 실행 중인 프로세스가 없습니다");
                        return CommandExit.Success;
                    }

                    targets.Add(target);
                }
                else
                {
                    var listeningProcessIDs = FindListeningProcessIDs(port, out var errorMessage);
                    if (listeningProcessIDs == null)
                    {
                        Log.Error($"포트 {port} 사용 프로세스를 조회하지 못했습니다. {errorMessage}");
                        return CommandExit.Failure;
                    }

                    if (listeningProcessIDs.Count == 0)
                    {
                        Log.Information($"포트 {port} 를 사용하는 프로세스가 없습니다");
                        return CommandExit.Success;
                    }

                    foreach (var listeningProcessID in listeningProcessIDs)
                    {
                        var target = ackProcesses.FirstOrDefault(process => process.Id == listeningProcessID);
                        if (target == null)
                        {
                            Log.Error($"포트 {port} 를 사용하는 ProcessID:{listeningProcessID} 는 ack 프로세스가 아니어서 종료하지 않습니다");
                            return CommandExit.Failure;
                        }

                        targets.Add(target);
                    }
                }

                var exitCode = CommandExit.Success;
                foreach (var target in targets)
                {
                    try
                    {
                        target.Kill(true);
                        target.WaitForExit(KillWaitMilliseconds);
                        Log.Information($"ProcessID:{target.Id} 프로세스를 종료했습니다");
                    }
                    catch (Exception exception)
                    {
                        Log.Error(exception, $"ProcessID:{target.Id} 프로세스 Kill 오류");
                        exitCode = CommandExit.Failure;
                    }
                }

                return exitCode;
            }));

            rootCommand.Add(subCommandStop);
        }

        private static List<Process> FindAckProcesses()
        {
            var currentId = Environment.ProcessId;
            var result = new List<Process>();
            foreach (var process in Process.GetProcessesByName("ack"))
            {
                if (process.Id != currentId)
                {
                    result.Add(process);
                }
            }

            var dotnetProcesses = Process.GetProcessesByName("dotnet").Where(process => process.Id != currentId).ToList();
            if (dotnetProcesses.Count > 0)
            {
                var commandLines = GetDotnetCommandLines();
                foreach (var process in dotnetProcesses)
                {
                    if (commandLines.TryGetValue(process.Id, out var commandLine) == true && AckDllRegex().IsMatch(commandLine) == true)
                    {
                        result.Add(process);
                    }
                }
            }

            return result;
        }

        private static Dictionary<int, string> GetDotnetCommandLines()
        {
            var result = new Dictionary<int, string>();
            var startInfo = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) == true
                ? new ProcessStartInfo("powershell")
                : new ProcessStartInfo("ps");

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) == true)
            {
                startInfo.ArgumentList.Add("-NoProfile");
                startInfo.ArgumentList.Add("-Command");
                startInfo.ArgumentList.Add("Get-CimInstance Win32_Process -Filter \"Name='dotnet.exe'\" | ForEach-Object { \"$($_.ProcessId)|$($_.CommandLine)\" }");
            }
            else
            {
                startInfo.ArgumentList.Add("-eo");
                startInfo.ArgumentList.Add("pid=,args=");
            }

            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;

            try
            {
                using var process = Process.Start(startInfo);
                if (process == null)
                {
                    return result;
                }

                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();

                foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmedLine = line.Trim();
                    var separatorIndex = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) == true ? trimmedLine.IndexOf('|') : trimmedLine.IndexOf(' ');
                    if (separatorIndex > 0 && int.TryParse(trimmedLine.AsSpan(0, separatorIndex), out var processID) == true)
                    {
                        result[processID] = trimmedLine[(separatorIndex + 1)..];
                    }
                }
            }
            catch (Exception exception)
            {
                Log.Error(exception, "dotnet 프로세스 명령줄 조회 오류");
            }

            return result;
        }

        private static bool IsProcessRunning(int processID)
        {
            try
            {
                using var process = Process.GetProcessById(processID);
                return process.HasExited == false;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static List<int>? FindListeningProcessIDs(int port, out string errorMessage)
        {
            errorMessage = "";
            var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) == true;
            var netstatScript = isWindows == true ? $"netstat -ano | findstr /R /C:\"LISTENING\"" : $"lsof -iTCP -n -P | grep -E '(LISTEN)'";
            var netstatResult = CommandHelper.RunScript($"{netstatScript}", false, true, true);
            if (netstatResult.Count == 0 || netstatResult[0].Item1 != 0)
            {
                errorMessage = netstatResult.Count == 0 ? "" : netstatResult[0].Item3.ToStringSafe();
                return null;
            }

            var netstatOutput = netstatResult[0].Item2.ToStringSafe();
            var matches = isWindows == true ? MyRegex().Matches(netstatOutput) : MyRegex1().Matches(netstatOutput);
            var result = new List<int>();
            foreach (Match match in matches)
            {
                if (int.TryParse(match.Groups["pid"].Value, out var processID) == true
                    && int.TryParse(match.Groups["port"].Value, out var portNumber) == true
                    && portNumber == port
                    && result.Contains(processID) == false)
                {
                    result.Add(processID);
                }
            }

            return result;
        }

        [GeneratedRegex(@"TCP\s+(?<ip>\d+\.\d+\.\d+\.\d+|\[[0-9a-fA-F:%.]+\]):(?<port>\d+)\s+.*LISTENING\s+(?<pid>\d+)")]
        private static partial Regex MyRegex();
        [GeneratedRegex(@"(\w+)\s+(?<pid>\d+)\s+\w+\s+\d+u\s+\w+\s+\w+\s+\d+t\d+\s+TCP\s+(?<ip>\d+\.\d+\.\d+\.\d+|\[[0-9a-fA-F:%.]+\]|\*):(?<port>\d+)\s+\(LISTEN\)")]
        private static partial Regex MyRegex1();
        [GeneratedRegex(@"(^|[\s""/\\])ack\.dll(\s|""|$)", RegexOptions.IgnoreCase)]
        private static partial Regex AckDllRegex();
    }
}
