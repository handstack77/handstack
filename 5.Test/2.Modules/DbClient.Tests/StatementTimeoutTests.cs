using System;
using System.IO;

using dbclient.Entity;
using dbclient.Extensions;

using Serilog;

using Xunit;

namespace DbClient.Tests
{
    [Collection("ContractBasePath")]
    public class StatementTimeoutTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "dbclient-timeout-" + Guid.NewGuid().ToString("N"));
        private readonly System.Collections.Generic.List<string> originalContractBasePath = [.. ModuleConfiguration.ContractBasePath];

        public StatementTimeoutTests()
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

        private StatementMap Load(string transaction, string statementAttributes)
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
                        <statement id="T1" seq="0" use="Y"{statementAttributes}>
                            SELECT 1;
                        </statement>
                    </commands>
                </mapper>
                """);

            Assert.True(DatabaseMapper.AddStatementMap(transaction + ".xml", true, new LoggerConfiguration().CreateLogger()));
            var statementMap = DatabaseMapper.GetStatementMap($"HDS|ZZP|{transaction}|T100");
            Assert.NotNull(statementMap);
            return statementMap;
        }

        [Fact]
        public void OmittedTimeoutIsNegativeSoDefaultCommandTimeoutApplies()
        {
            Assert.Equal(-1, Load("TO0001", "").Timeout);
        }

        [Fact]
        public void ExplicitZeroStaysZeroMeaningNoLimit()
        {
            Assert.Equal(0, Load("TO0002", " timeout=\"0\"").Timeout);
        }

        [Fact]
        public void ExplicitPositiveTimeoutIsKept()
        {
            Assert.Equal(45, Load("TO0003", " timeout=\"45\"").Timeout);
        }

        [Fact]
        public void UnparsableTimeoutFallsBackToDefault()
        {
            Assert.Equal(-1, Load("TO0004", " timeout=\"abc\"").Timeout);
        }

        [Fact]
        public void NewStatementMapDefaultsToNegativeTimeout()
        {
            Assert.Equal(-1, new StatementMap().Timeout);
        }
    }
}
