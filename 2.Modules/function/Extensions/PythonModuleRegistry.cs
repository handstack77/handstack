using System;
using System.Collections.Generic;
using System.IO;

using Python.Runtime;

namespace function.Extensions
{
    internal static class PythonModuleRegistry
    {
        private static readonly object syncRoot = new();
        private static readonly Dictionary<string, DateTime> loadedSourceTimes = new(StringComparer.OrdinalIgnoreCase);

        internal static bool EnsureEngine()
        {
            lock (syncRoot)
            {
                if (PythonEngine.IsInitialized == true)
                {
                    return true;
                }

                if (Runtime.PythonDLL == null)
                {
                    return false;
                }

                PythonEngine.Initialize();
                PythonEngine.BeginAllowThreads();
                return true;
            }
        }

        internal static bool PrepareModuleFile(string programPath, string mainFilePath)
        {
            lock (syncRoot)
            {
                var sourceWriteTime = File.GetLastWriteTimeUtc(programPath);
                if (File.Exists(mainFilePath) == true
                    && loadedSourceTimes.TryGetValue(mainFilePath, out var loadedWriteTime) == true
                    && loadedWriteTime == sourceWriteTime)
                {
                    return false;
                }

                File.Copy(programPath, mainFilePath, true);
                loadedSourceTimes[mainFilePath] = sourceWriteTime;
                return true;
            }
        }

        internal static void Invalidate(string mainFilePath)
        {
            lock (syncRoot)
            {
                loadedSourceTimes.Remove(mainFilePath);
            }
        }
    }
}
