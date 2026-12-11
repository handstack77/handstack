using System;
using System.CommandLine;
using System.IO;

using HandStack.Core.ExtensionMethod;

using Serilog;

namespace handstack
{
    internal static class PurgeContractsCommand
    {
        private static readonly string[] ContractSubDirectories = new[] { "dbclient", "transact", "wwwroot", "repository", "function" };

        public static void Register(RootCommand rootCommand, HandstackCommandContext context)
        {
            var optionAckFile = context.OptionAckFile;
            var optionDirectory = context.OptionDirectory;

            var subCommandPurgeContracts = new Command("purgecontracts", "모듈의 Contracts를 사용하도록 ack 프로그램의 contracts 내 중복 파일을 삭제합니다") {
                optionAckFile, optionDirectory
            };

            subCommandPurgeContracts.SetAction((parseResult) => CommandExit.Run("purgecontracts", () =>
            {
                var ackFile = parseResult.GetValue(optionAckFile);
                var directory = parseResult.GetValue(optionDirectory);

                if (ackFile != null && ackFile.Exists == true && directory != null && directory.Exists == true)
                {
                    var ackHomePath = (ackFile.Directory?.Parent?.FullName.Replace("\\", "/")).ToStringSafe();
                    var targetContractDir = PathExtensions.Combine(ackHomePath, "contracts");
                    var baseDir = directory.FullName.Replace("\\", "/");

                    try
                    {
                        var subDirs = ContractSubDirectories;
                        foreach (var subDir in subDirs)
                        {
                            var dirPath = PathExtensions.Combine(baseDir, subDir);
                            if (Directory.Exists(dirPath))
                            {
                                var files = Directory.GetFiles(dirPath, "*", SearchOption.AllDirectories);
                                foreach (var baseFile in files)
                                {
                                    var targetFile = baseFile.Replace(baseDir, targetContractDir);
                                    if (File.Exists(targetFile) == true)
                                    {
                                        File.Delete(targetFile);
                                        Log.Information($"{targetFile} contract 파일 삭제");
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        Log.Error(exception, $"purgecontracts 오류");
                        return CommandExit.Failure;
                    }
                }
                else
                {
                    Log.Information($"ackFile:{ackFile?.FullName.Replace("\\", "/")} 파일 확인 또는 settings:{directory?.FullName.Replace("\\", "/")} 파일 확인이 필요합니다");
                    return CommandExit.Failure;
                }

                return CommandExit.Success;
            }));

            rootCommand.Add(subCommandPurgeContracts);
        }
    }
}
