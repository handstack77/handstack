using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using HandStack.Core.ExtensionMethod;
using HandStack.Core.Helpers;

using Serilog;

namespace handstack
{
    internal static partial class TaskCommand
    {
        public static void Register(RootCommand rootCommand, HandstackCommandContext context)
        {
            var optionValue = context.OptionValue;
            var optionFile = context.OptionFile;

            var subCommandTask = new Command("task", "운영체제에 따라 사전에 정의된 배치 스크립트 업무를 수행합니다") {
                optionFile, optionValue
            };

            subCommandTask.SetAction((parseResult) => CommandExit.Run("task", () =>
            {
                var file = parseResult.GetValue(optionFile);
                var value = parseResult.GetValue(optionValue);

                if (file == null || file.Exists == false || file.Name != "task.json" || string.IsNullOrWhiteSpace(value) == true)
                {
                    Log.Information($"file:{file?.FullName.Replace("\\", "/")}, value:{value} 확인이 필요합니다");
                    return CommandExit.Failure;
                }

                var taskFilePath = file.FullName.Replace("\\", "/");
                var command = value.ToStringSafe();
                if (command.StartsWith("*:") == true)
                {
                    var tasks = Program.BindTasks(taskFilePath, command);
                    if (tasks == null || tasks.Count == 0)
                    {
                        return CommandExit.Failure;
                    }

                    foreach (var task in tasks)
                    {
                        if (RunningTask(file, task) != CommandExit.Success)
                        {
                            return CommandExit.Failure;
                        }
                    }
                }
                else
                {
                    var commands = command.SplitAndTrim(';');
                    foreach (var item in commands)
                    {
                        var task = Program.BindTask(taskFilePath, item);
                        if (task == null || RunningTask(file, task) != CommandExit.Success)
                        {
                            return CommandExit.Failure;
                        }
                    }
                }

                return CommandExit.Success;
            }));

            rootCommand.Add(subCommandTask);
        }

        private static int RunningTask(FileInfo file, Entity.Tasks task)
        {
            var taskVariables = new Dictionary<string, string>();
            foreach (var item in task.environments)
            {
                var itemValue = item.Key == "$DATE_STRING"
                    ? DateTime.Now.ToString(string.IsNullOrWhiteSpace(item.Value) == true ? "yyyy-MM-dd" : item.Value)
                    : item.Value;

                if (item.Key.StartsWith('$') == true)
                {
                    taskVariables[item.Key] = itemValue;
                    CommandHelper.EnvironmentVariables[item.Key.SubstringSafe(1).ToUpper()] = itemValue;
                }
                else
                {
                    CommandHelper.EnvironmentVariables[item.Key.ToUpper()] = itemValue;
                }
            }

            var commands = new List<string>();
            foreach (var taskCommand in task.commands)
            {
                var resolved = ReplaceTaskVariables(taskCommand, taskVariables);
                if (TryExpandEnvironmentTokens(resolved, out resolved, out var missingName) == false)
                {
                    Log.Error($"task 환경 변수 {missingName} 값이 설정되지 않았습니다. command: {taskCommand}");
                    return CommandExit.Failure;
                }

                commands.Add(resolved);
            }

            var basePath = ReplaceTaskVariables(task.basepath.ToStringSafe(), taskVariables);
            if (TryExpandEnvironmentTokens(basePath, out basePath, out var missingBasePathName) == false)
            {
                Log.Error($"task 환경 변수 {missingBasePathName} 값이 설정되지 않았습니다. basepath: {task.basepath}");
                return CommandExit.Failure;
            }

            basePath = Environment.ExpandEnvironmentVariables(basePath);
            var workingDirectory = string.IsNullOrWhiteSpace(basePath) == true ? (file.DirectoryName).ToStringSafe() : basePath;
            if (Directory.Exists(workingDirectory) == false)
            {
                Log.Error($"task 작업 디렉토리를 찾을 수 없습니다: {workingDirectory}");
                return CommandExit.Failure;
            }

            var scripts = string.Join(Environment.NewLine, commands);
            var scriptsResult = CommandHelper.RunScript(scripts, false, true, true, true, workingDirectory, task.ignoreExit);

            var failed = false;
            var commandIndex = 1;
            foreach (var item in scriptsResult)
            {
                if (item.Item1 != 0)
                {
                    Log.Error($"command: {commandIndex}, exitCode: {item.Item1}, error: {item.Item3}");
                    failed = true;
                }

                commandIndex++;
            }

            return failed == true && task.ignoreExit != true ? CommandExit.Failure : CommandExit.Success;
        }

        private static string ReplaceTaskVariables(string text, Dictionary<string, string> taskVariables)
        {
            var result = text;
            foreach (var variable in taskVariables.OrderByDescending(item => item.Key.Length))
            {
                result = result.Replace(variable.Key, variable.Value);
            }

            return result;
        }

        private static bool TryExpandEnvironmentTokens(string text, out string expanded, out string missingName)
        {
            var missing = "";
            expanded = EnvironmentTokenRegex().Replace(text, match =>
            {
                var name = match.Groups["name"].Value;
                var variableValue = CommandHelper.EnvironmentVariables.TryGetValue(name.ToUpper(), out var taskValue) == true ? taskValue : Environment.GetEnvironmentVariable(name);
                if (string.IsNullOrEmpty(variableValue) == true)
                {
                    missing = name;
                    return match.Value;
                }

                return variableValue;
            });

            missingName = missing;
            return string.IsNullOrEmpty(missing) == true;
        }

        [GeneratedRegex(@"\$\{(?<name>[A-Za-z_][A-Za-z0-9_]*)\}")]
        private static partial Regex EnvironmentTokenRegex();
    }
}
