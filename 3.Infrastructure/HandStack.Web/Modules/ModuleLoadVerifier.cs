using System;
using System.Collections.Generic;
using System.Linq;

namespace HandStack.Web.Modules
{
    public static class ModuleLoadVerifier
    {
        public static List<string> FindUnloadedModuleNames(IEnumerable<string> requestedEntries, IEnumerable<ModuleInfo> loadedModules)
        {
            var loadedModuleIDs = new HashSet<string>(loadedModules.Select(module => module.ModuleID), StringComparer.Ordinal);
            var unloadedModuleNames = new List<string>();
            foreach (var requestedEntry in requestedEntries)
            {
                var requestedName = requestedEntry.Split('|')[0].Trim();
                if (string.IsNullOrWhiteSpace(requestedName) == false
                    && loadedModuleIDs.Contains(requestedName) == false
                    && unloadedModuleNames.Contains(requestedName) == false)
                {
                    unloadedModuleNames.Add(requestedName);
                }
            }

            return unloadedModuleNames;
        }
    }
}
