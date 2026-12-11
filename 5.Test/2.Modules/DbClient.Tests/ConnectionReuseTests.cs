using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using dbclient.DataClient;
using dbclient.Entity;

using HandStack.Data;
using HandStack.Web.MessageContract.Message;

using Xunit;

namespace DbClient.Tests
{
    public class ConnectionReuseTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "dbclient-conn-" + Guid.NewGuid().ToString("N"));

        public ConnectionReuseTests()
        {
            Directory.CreateDirectory(directory);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch (IOException)
            {
            }
        }

        private string ConnectionString(string name) => $"Data Source={Path.Combine(directory, name).Replace("\\", "/")};Version=3;Pooling=False;";

        private static KeyValuePair<string, TransactionDynamicObjects> Item(string key, string connectionString, DataProviders provider = DataProviders.SQLite)
        {
            return new KeyValuePair<string, TransactionDynamicObjects>(key, new TransactionDynamicObjects
            {
                ConnectionString = connectionString,
                DataProvider = provider,
                Statement = new StatementMap()
            });
        }

        private static DatabaseTransactionObjects Create(DynamicRequest request, List<DatabaseTransactionObjects> pool, KeyValuePair<string, TransactionDynamicObjects> item)
        {
            return QueryDataClient.CreateDatabaseTransactionFactory(request, pool, item, item.Value.Statement, item.Value.DataProvider);
        }

        private static void CloseAll(List<DatabaseTransactionObjects> pool)
        {
            foreach (var item in pool)
            {
                item.DatabaseTransaction?.Dispose();
                item.ConnectionFactory?.Dispose();
            }
        }

        [Fact]
        public void StatementsOnTheSameDatabaseShareOneConnection()
        {
            var request = new DynamicRequest();
            var pool = new List<DatabaseTransactionObjects>();
            var first = Create(request, pool, Item("HDS|ZZP|ZZC040|RD0100_0", ConnectionString("a.db")));
            var second = Create(request, pool, Item("HDS|ZZP|ZZC040|RD0100_1", ConnectionString("a.db")));
            Assert.Same(first, second);
            Assert.Single(pool);
            CloseAll(pool);
        }

        [Fact]
        public void StatementsOnDifferentDatabasesGetTheirOwnConnection()
        {
            var request = new DynamicRequest();
            var pool = new List<DatabaseTransactionObjects>();
            var first = Create(request, pool, Item("HDS|ZZP|ZZC040|RD0100_0", ConnectionString("a.db")));
            var second = Create(request, pool, Item("HDS|ZZP|ZZC041|RD0100_1", ConnectionString("b.db")));
            var third = Create(request, pool, Item("HDS|ZZP|ZZC040|RD0100_2", ConnectionString("a.db")));
            Assert.NotSame(first, second);
            Assert.Same(first, third);
            Assert.Equal(2, pool.Count);
            CloseAll(pool);
        }

        [Fact]
        public void StatementKeyContentDoesNotDecideWhetherAConnectionIsCreated()
        {
            var request = new DynamicRequest();
            var pool = new List<DatabaseTransactionObjects>();
            var created = Create(request, pool, Item("HDS|ZZP|ZZC040|UD_01_2", ConnectionString("a.db")));
            Assert.NotNull(created.ConnectionFactory);
            Assert.Single(pool);
            CloseAll(pool);
        }

        [Fact]
        public void TransactionRequestBeginsOneTransactionPerDatabase()
        {
            var request = new DynamicRequest { IsTransaction = true };
            var pool = new List<DatabaseTransactionObjects>();
            var first = Create(request, pool, Item("HDS|ZZP|ZZC040|RD0100_0", ConnectionString("a.db")));
            var second = Create(request, pool, Item("HDS|ZZP|ZZC041|RD0100_1", ConnectionString("b.db")));
            var third = Create(request, pool, Item("HDS|ZZP|ZZC040|RD0100_2", ConnectionString("a.db")));
            Assert.NotNull(first.DatabaseTransaction);
            Assert.NotNull(second.DatabaseTransaction);
            Assert.NotSame(first.DatabaseTransaction, second.DatabaseTransaction);
            Assert.Same(first.DatabaseTransaction, third.DatabaseTransaction);
            CloseAll(pool);
        }
    }
}
