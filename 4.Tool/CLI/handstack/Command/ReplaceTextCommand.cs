using System;
using System.CommandLine;

using HandStack.Core.ExtensionMethod;

using Serilog;

namespace handstack
{
    internal static class ReplaceTextCommand
    {
        public static void Register(RootCommand rootCommand, HandstackCommandContext context)
        {
            var optionFile = context.OptionFile;
            var optionFind = context.OptionFind;
            var optionReplaceExpressions = context.OptionReplaceExpressions;

            var subCommandReplaceText = new Command("replacetext", "텍스트 파일의 특정 문자열을 치환합니다") {
                optionFile, optionFind, optionReplaceExpressions
            };

            subCommandReplaceText.SetAction((parseResult) => CommandExit.Run("replacetext", () =>
            {
                var file = parseResult.GetValue(optionFile);
                var find = parseResult.GetValue(optionFind).ToStringSafe();
                var replaceExpressions = parseResult.GetValue(optionReplaceExpressions) ?? Array.Empty<string>();

                if (file != null && file.Exists == true)
                {
                    var replaceMappings = Program.BindReplaceMappings(find, replaceExpressions);
                    if (replaceMappings.Count > 0)
                    {
                        try
                        {
                            foreach (var replaceMapping in replaceMappings)
                            {
                                Program.ReplaceInFile(file, replaceMapping.Key, replaceMapping.Value);
                            }
                        }
                        catch (Exception exception)
                        {
                            Log.Error(exception, "replacetext 오류");
                            return CommandExit.Failure;
                        }
                    }
                    else
                    {
                        Log.Information("--find 와 --replace 또는 --replace find=replace 치환 규칙 확인이 필요합니다");
                        return CommandExit.Failure;
                    }
                }
                else
                {
                    Log.Information($"file:{file?.FullName.Replace("\\", "/")} 확인이 필요합니다");
                    return CommandExit.Failure;
                }

                return CommandExit.Success;
            }));

            rootCommand.Add(subCommandReplaceText);
        }
    }
}
