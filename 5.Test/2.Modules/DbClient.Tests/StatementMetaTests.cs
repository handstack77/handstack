using System;
using System.Collections.Generic;
using System.IO;

using dbclient.DataClient;
using dbclient.Entity;
using dbclient.Extensions;

using HandStack.Web.MessageContract.DataObject;

using Serilog;

using Xunit;

namespace DbClient.Tests
{
    [Collection("ContractBasePath")]
    public class StatementMetaTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "dbclient-meta-" + Guid.NewGuid().ToString("N"));
        private readonly List<string> originalContractBasePath = [.. ModuleConfiguration.ContractBasePath];

        public StatementMetaTests()
        {
            Directory.CreateDirectory(directory);
            ModuleConfiguration.ContractBasePath = [directory];
        }

        public void Dispose()
        {
            ModuleConfiguration.ContractBasePath = originalContractBasePath;
            try
            {
                Directory.Delete(directory, true);
            }
            catch (IOException)
            {
            }
        }

        private void Load(string transaction, string statements)
        {
            File.WriteAllText(Path.Combine(directory, transaction + ".xml"), $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <mapper xmlns="contract.xsd">
                    <header>
                        <application>HDS</application>
                        <project>ZZP</project>
                        <transaction>{transaction}</transaction>
                        <datasource>DB01</datasource>
                        <use>Y</use>
                    </header>
                    <commands>
                        {statements}
                    </commands>
                </mapper>
                """);

            Assert.True(DatabaseMapper.AddStatementMap(transaction + ".xml", true, new LoggerConfiguration().CreateLogger()));
        }

        [Fact]
        public void TransactionLogAttributeIsReadPerStatement()
        {
            Load("ML0001", "<statement id=\"T1\" seq=\"0\" transactionlog=\"Y\">SELECT 1;</statement><statement id=\"T2\" seq=\"0\">SELECT 2;</statement>");

            Assert.True(DatabaseMapper.GetStatementMap("HDS|ZZP|ML0001|T100")!.TransactionLog);
            Assert.False(DatabaseMapper.GetStatementMap("HDS|ZZP|ML0001|T200")!.TransactionLog);
        }

        [Fact]
        public void StatementWithUseNIsNotRegistered()
        {
            Load("ML0002", "<statement id=\"T1\" seq=\"0\" use=\"N\">SELECT 1;</statement><statement id=\"T2\" seq=\"0\" use=\"Y\">SELECT 2;</statement><statement id=\"T3\" seq=\"0\">SELECT 3;</statement>");

            Assert.Null(DatabaseMapper.GetStatementMap("HDS|ZZP|ML0002|T100"));
            Assert.NotNull(DatabaseMapper.GetStatementMap("HDS|ZZP|ML0002|T200"));
            Assert.NotNull(DatabaseMapper.GetStatementMap("HDS|ZZP|ML0002|T300"));
        }

        [Fact]
        public void RequiredParameterWithoutValueOrDefaultIsRejected()
        {
            var map = new DbParameterMap { Name = "@UserID", IsRequired = true, DefaultValue = "" };

            Assert.Throws<InvalidOperationException>(() => QueryDataClient.EnsureRequiredParameter(map, null));
            Assert.Throws<InvalidOperationException>(() => QueryDataClient.EnsureRequiredParameter(map, new DynamicParameter { ParameterName = "UserID", Value = "  " }));
            Assert.Throws<InvalidOperationException>(() => QueryDataClient.EnsureRequiredParameter(new DbParameterMap { Name = "@UserID", IsRequired = true, DefaultValue = "NULL" }, null));
        }

        [Fact]
        public void RequiredParameterIsAcceptedWithValueOrDefault()
        {
            QueryDataClient.EnsureRequiredParameter(new DbParameterMap { Name = "@UserID", IsRequired = true, DefaultValue = "" }, new DynamicParameter { ParameterName = "UserID", Value = "u1" });
            QueryDataClient.EnsureRequiredParameter(new DbParameterMap { Name = "@UserID", IsRequired = true, DefaultValue = "@GUID" }, null);
            QueryDataClient.EnsureRequiredParameter(new DbParameterMap { Name = "@UserID", IsRequired = false, DefaultValue = "" }, null);
        }
    }
}
