using System;
using System.CommandLine;
using System.IO;

using HandStack.Core.ExtensionMethod;

using Serilog;

namespace handstack
{
    internal static class CompressCommand
    {
        public static void Register(RootCommand rootCommand, HandstackCommandContext context)
        {
            var optionKey = context.OptionKey;
            var optionDirectory = context.OptionDirectory;
            var optionFile = context.OptionFile;

            var subCommandCompress = new Command("compress", "지정된 디렉터리에서 파일 및 디렉터리를 포함하는 Zip 파일을 만듭니다") {
                optionDirectory, optionFile, optionKey
            };

            subCommandCompress.SetAction((parseResult) => CommandExit.Run("compress", () =>
            {
                var directory = parseResult.GetValue(optionDirectory);
                var file = parseResult.GetValue(optionFile);

                try
                {
                    if (directory != null && directory.Parent != null && directory.Exists == true)
                    {
                        if (file != null && file.Exists == true)
                        {
                            file.Delete();
                        }

                        var zipFileName = (file?.FullName.Replace("\\", "/")).ToStringSafe();
                        if (file != null && file.Extension != ".zip")
                        {
                            zipFileName = $"{zipFileName}.zip";
                        }

                        if (string.IsNullOrWhiteSpace(zipFileName) == true)
                        {
                            zipFileName = PathExtensions.Combine(directory.Parent.FullName.Replace("\\", "/"), $"{directory.Name}.zip");
                        }

                        if (File.Exists(zipFileName) == true)
                        {
                            File.Delete(zipFileName);
                        }

                        Program.CreateZipFromDirectoryWithProgress(directory.FullName.Replace("\\", "/"), zipFileName);
                    }
                    else
                    {
                        Log.Information($"directory:{directory?.FullName.Replace("\\", "/")}, file:{file?.FullName.Replace("\\", "/")} 확인이 필요합니다");
                        return CommandExit.Failure;
                    }
                }
                catch (Exception exception)
                {
                    Log.Error(exception, $"compress 오류");
                    return CommandExit.Failure;
                }

                return CommandExit.Success;
            }));

            rootCommand.Add(subCommandCompress);
        }
    }
}
