using System;
using System.IO;
using System.Linq;

namespace repository.Extensions
{
    public static class StoragePathGuard
    {
        private static readonly char[] PathSeparators = ['/', '\\'];

        private static readonly string[] ReservedDeviceNames =
        [
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
            "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"
        ];

        private static StringComparison PathComparison => OperatingSystem.IsWindows() == true ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        public static bool IsSafeFileName(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) == true)
            {
                return false;
            }

            if (fileName.IndexOfAny(PathSeparators) > -1
                || fileName.Contains(':') == true
                || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) > -1)
            {
                return false;
            }

            if (fileName.EndsWith('.') == true || fileName.EndsWith(' ') == true)
            {
                return false;
            }

            var deviceName = fileName.Split('.')[0].TrimEnd(' ');
            return ReservedDeviceNames.Contains(deviceName, StringComparer.OrdinalIgnoreCase) == false;
        }

        public static bool TryResolveChildPath(string basePath, string childPath, out string resolvedPath)
        {
            resolvedPath = "";
            if (string.IsNullOrWhiteSpace(basePath) == true || string.IsNullOrWhiteSpace(childPath) == true)
            {
                return false;
            }

            var normalizedChildPath = NormalizeSeparators(childPath).TrimStart(Path.DirectorySeparatorChar);
            var fullBasePath = GetFullBasePath(basePath);
            var fullPath = Path.GetFullPath(Path.Combine(fullBasePath, normalizedChildPath));
            if (fullPath.Equals(fullBasePath, PathComparison) == true || IsUnder(fullBasePath, fullPath) == true)
            {
                resolvedPath = fullPath;
                return true;
            }

            return false;
        }

        public static bool IsFileUnderDirectory(string directoryPath, string filePath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) == true || string.IsNullOrWhiteSpace(filePath) == true)
            {
                return false;
            }

            var fullBasePath = GetFullBasePath(directoryPath);
            var fullPath = Path.GetFullPath(Path.Combine(fullBasePath, NormalizeSeparators(filePath)));
            return IsUnder(fullBasePath, fullPath);
        }

        private static string NormalizeSeparators(string path)
        {
            return path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        }

        private static string GetFullBasePath(string basePath)
        {
            return Path.GetFullPath(basePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static bool IsUnder(string fullBasePath, string fullPath)
        {
            return fullPath.Length > fullBasePath.Length + 1
                && fullPath.StartsWith(fullBasePath + Path.DirectorySeparatorChar, PathComparison) == true;
        }
    }
}
