using System.Collections.Generic;

using HandStack.Data;

namespace dbclient.Entity
{
    public record DataSourceMap
    {
        public string ApplicationID { get; set; }

        public List<string> ProjectListID { get; set; }

        public DataProviders DataProvider { get; set; }

        public string ConnectionString { get; set; }

        public string TransactionIsolationLevel { get; set; }

        public DataSourceMap()
        {
            ApplicationID = "";
            ProjectListID = [];
            DataProvider = DataProviders.SqlServer;
            ConnectionString = "";
            TransactionIsolationLevel = "ReadCommitted";
        }
    }
}
