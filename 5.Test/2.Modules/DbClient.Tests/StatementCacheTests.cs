using System;
using System.Collections.Generic;
using System.IO;

using dbclient.Entity;
using dbclient.Extensions;

using HtmlAgilityPack;

using Newtonsoft.Json.Linq;

using Serilog;

using Xunit;

namespace DbClient.Tests
{
    [Collection("ContractBasePath")]
    public class StatementCacheTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "dbclient-cache-" + Guid.NewGuid().ToString("N"));
        private readonly List<string> originalContractBasePath = [.. ModuleConfiguration.ContractBasePath];

        public StatementCacheTests()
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

        private void Write(string transaction, string statements)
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
        public void StatementRemovedFromFileIsRemovedFromCacheOnReload()
        {
            Write("CC0001", "<statement id=\"S1\" seq=\"0\">SELECT 1;</statement><statement id=\"S2\" seq=\"0\">SELECT 2;</statement>");
            Assert.NotNull(DatabaseMapper.GetStatementMap("HDS|ZZP|CC0001|S100"));
            Assert.NotNull(DatabaseMapper.GetStatementMap("HDS|ZZP|CC0001|S200"));

            Write("CC0001", "<statement id=\"S1\" seq=\"0\">SELECT 1;</statement>");

            Assert.NotNull(DatabaseMapper.GetStatementMap("HDS|ZZP|CC0001|S100"));
            Assert.Null(DatabaseMapper.GetStatementMap("HDS|ZZP|CC0001|S200"));
        }

        [Fact]
        public void StatementSwitchedToUseNIsRemovedFromCacheOnReload()
        {
            Write("CC0002", "<statement id=\"S1\" seq=\"0\">SELECT 1;</statement>");
            Assert.NotNull(DatabaseMapper.GetStatementMap("HDS|ZZP|CC0002|S100"));

            Write("CC0002", "<statement id=\"S1\" seq=\"0\" use=\"N\">SELECT 1;</statement>");

            Assert.Null(DatabaseMapper.GetStatementMap("HDS|ZZP|CC0002|S100"));
        }

        [Fact]
        public void StatementUpdatedInFileKeepsNewDefinitionOnReload()
        {
            Write("CC0003", "<statement id=\"S1\" seq=\"0\" timeout=\"5\">SELECT 1;</statement>");
            Write("CC0003", "<statement id=\"S1\" seq=\"0\" timeout=\"9\">SELECT 1;</statement>");

            Assert.Equal(9, DatabaseMapper.GetStatementMap("HDS|ZZP|CC0003|S100")!.Timeout);
        }

        private static HtmlNode CreateForeachNode()
        {
            var document = new HtmlDocument();
            document.LoadHtml("<foreach collection=\"ids\" item=\"id\" open=\"(\" close=\")\" separator=\",\">#{id}</foreach>");
            return document.DocumentNode.FirstChild;
        }

        [Fact]
        public void ForeachKeepsCollectionAndDoesNotLeakItem()
        {
            var parameters = new JObject { ["ids"] = "[\"a\",\"b\"]" };

            var first = DatabaseMapper.ConvertForeach(CreateForeachNode(), parameters);
            var second = DatabaseMapper.ConvertForeach(CreateForeachNode(), parameters);

            Assert.Equal("('a','b')", first);
            Assert.Equal(first, second);
            Assert.True(parameters.ContainsKey("ids"));
            Assert.False(parameters.ContainsKey("id"));
        }

        [Fact]
        public void ForeachRestoresPreviousItemValue()
        {
            var parameters = new JObject { ["ids"] = "[\"a\",\"b\"]", ["id"] = "keep" };

            DatabaseMapper.ConvertForeach(CreateForeachNode(), parameters);

            Assert.Equal("keep", parameters["id"]!.ToString());
        }
    }
}
