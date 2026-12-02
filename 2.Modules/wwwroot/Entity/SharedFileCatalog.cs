using System.Collections.Generic;

namespace wwwroot.Entity
{
    public class SharedFileCatalog
    {
        public List<SharedFileEntry> Items { get; set; }

        public SharedFileCatalog()
        {
            Items = [];
        }
    }

    public class SharedFileEntry
    {
        public string RequestPath { get; set; }

        public string HostFilePath { get; set; }

        public SharedFileEntry()
        {
            RequestPath = "";
            HostFilePath = "";
        }
    }
}
