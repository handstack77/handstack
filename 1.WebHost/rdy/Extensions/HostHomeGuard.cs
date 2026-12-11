using System;
using System.IO;

using Serilog;

namespace rdy.Extensions
{
    internal static class HostHomeGuard
    {
        private const string InstanceLockFileName = "ack.lock";
        private const string ContractsDirectoryName = "contracts";
        private const string LogCategory = "HostHomeGuard";

        private static FileStream? instanceLockStream;

        public static void AcquireInstanceLock(string homePath)
        {
            if (instanceLockStream != null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(homePath) == true)
            {
                throw FailWith("HANDSTACK_HOME 경로를 확인할 수 없어 실행 잠금을 만들 수 없습니다");
            }

            var lockFilePath = Path.Combine(homePath, InstanceLockFileName);
            try
            {
                instanceLockStream = new FileStream(lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException exception)
            {
                throw FailWith($"같은 HANDSTACK_HOME({homePath})을 사용하는 다른 ack/rdy 프로세스가 이미 실행 중입니다. 잠금 파일: {lockFilePath}", exception);
            }
            catch (UnauthorizedAccessException exception)
            {
                throw FailWith($"실행 잠금 파일에 접근할 수 없습니다: {lockFilePath}", exception);
            }
        }

        public static void PurgeContracts(string entryBasePath, string contractsPath)
        {
            var contractsDirectory = new DirectoryInfo(contractsPath);
            if (contractsDirectory.Exists == false)
            {
                return;
            }

            var homeFullPath = TrimTrailingSeparator(Path.GetFullPath(Path.Combine(entryBasePath, "..")));
            var homePathRoot = TrimTrailingSeparator(Path.GetPathRoot(homeFullPath) ?? "");
            if (string.IsNullOrEmpty(homeFullPath) == true || string.Equals(homeFullPath, homePathRoot, PathComparison) == true)
            {
                throw FailWith($"contracts 삭제를 중단합니다. HANDSTACK_HOME이 파일 시스템 루트입니다: {homeFullPath}");
            }

            var expectedContractsPath = Path.Combine(homeFullPath, ContractsDirectoryName);
            var actualContractsPath = TrimTrailingSeparator(Path.GetFullPath(contractsDirectory.FullName));
            if (string.Equals(actualContractsPath, expectedContractsPath, PathComparison) == false
                || string.Equals(contractsDirectory.Name, ContractsDirectoryName, PathComparison) == false)
            {
                throw FailWith($"contracts 삭제를 중단합니다. 대상이 HANDSTACK_HOME 하위 contracts가 아닙니다. 대상: {actualContractsPath}, 기대: {expectedContractsPath}");
            }

            if (contractsDirectory.LinkTarget != null || contractsDirectory.Attributes.HasFlag(FileAttributes.ReparsePoint) == true)
            {
                throw FailWith($"contracts 삭제를 중단합니다. 대상이 심볼릭 링크 또는 정션입니다: {actualContractsPath}");
            }

            foreach (var file in contractsDirectory.GetFiles())
            {
                file.Delete();
            }

            foreach (var subdirectory in contractsDirectory.GetDirectories())
            {
                subdirectory.Delete(true);
            }
        }

        private static StringComparison PathComparison => OperatingSystem.IsWindows() == true || OperatingSystem.IsMacOS() == true ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private static string TrimTrailingSeparator(string path)
        {
            var root = Path.GetPathRoot(path) ?? "";
            return path.Length > root.Length ? path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : path;
        }

        private static InvalidOperationException FailWith(string message, Exception? innerException = null)
        {
            if (innerException == null)
            {
                Log.Error("[{LogCategory}] {Message}", LogCategory, message);
            }
            else
            {
                Log.Error(innerException, "[{LogCategory}] {Message}", LogCategory, message);
            }

            return new InvalidOperationException(message, innerException);
        }
    }
}
