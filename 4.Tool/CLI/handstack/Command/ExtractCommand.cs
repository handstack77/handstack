using System;
using System.CommandLine;

using HandStack.Core.ExtensionMethod;

using Serilog;

namespace handstack
{
    internal static class ExtractCommand
    {
        public static void Register(RootCommand rootCommand, HandstackCommandContext context)
        {
            var optionDirectory = context.OptionDirectory;
            var optionFile = context.OptionFile;
            var optionOptions = context.OptionOptions;

            var subCommandExtract = new Command("extract", "지정된 ZIP 파일의 모든 파일을 파일 시스템의 디렉터리에 추출합니다") {
                optionFile, optionDirectory, optionOptions
            };

            subCommandExtract.SetAction((parseResult) => CommandExit.Run("extract", () =>
            {
                var file = parseResult.GetValue(optionFile);
                var directory = parseResult.GetValue(optionDirectory);
                var options = parseResult.GetValue(optionOptions).ToStringSafe();

                try
                {
                    if (file != null && file.Exists == true && directory != null)
                    {
                        if (directory.Exists == true && options.ToBoolean() == true)
                        {
                            directory.Delete(true);
                        }

                        Program.ExtractZipToDirectoryWithProgress(file.FullName.Replace("\\", "/"), directory.FullName.Replace("\\", "/"));
                    }
                    else
                    {
                        Log.Information($"directory:{directory?.FullName.Replace("\\", "/")}, file:{file?.FullName.Replace("\\", "/")} 확인이 필요합니다");
                        return CommandExit.Failure;
                    }
                }
                catch (Exception exception)
                {
                    Log.Error(exception, $"extract 오류");
                    return CommandExit.Failure;
                }

                return CommandExit.Success;
            }));

            rootCommand.Add(subCommandExtract);
        }
    }
}
