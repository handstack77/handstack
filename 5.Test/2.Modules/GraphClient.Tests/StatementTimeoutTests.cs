using System;
using System.IO;
using System.Linq;

using graphclient.DataClient;
using graphclient.Entity;
using graphclient.Extensions;

using Serilog;

using Xunit;

namespace GraphClient.Tests
{
    public class StatementTimeoutTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "graphclient-timeout-" + Guid.NewGuid().ToString("N"));
        private readonly int originalDefault = ModuleConfiguration.DefaultCommandTimeout;
        private readonly int originalMax = ModuleConfiguration.MaxCommandTimeout;

        public StatementTimeoutTests()
        {
            Directory.CreateDirectory(directory);
            ModuleConfiguration.DefaultCommandTimeout = 30;
            ModuleConfiguration.MaxCommandTimeout = 300;
        }

        public void Dispose()
        {
            ModuleConfiguration.DefaultCommandTimeout = originalDefault;
            ModuleConfiguration.MaxCommandTimeout = originalMax;
            Directory.Delete(directory, true);
        }

        private GraphStatementMap Load(string statementAttributes)
        {
            var path = Path.Combine(directory, "GZZ010.xml");
            File.WriteAllText(path, $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <mapper xmlns="contract.xsd">
                    <header>
                        <application>HDS</application>
                        <project>ZZP</project>
                        <transaction>GZZ010</transaction>
                        <datasource>GRAPH01</datasource>
                        <use>Y</use>
                    </header>
                    <commands>
                        <statement id="GT01" seq="0" use="Y"{statementAttributes}>
                            RETURN 1 AS one
                        </statement>
                    </commands>
                </mapper>
                """);
            return Assert.Single(GraphMapper.LoadStatementMapsFromFile(path, new LoggerConfiguration().CreateLogger()));
        }

        [Fact]
        public void OmittedTimeoutUsesDefaultCommandTimeout()
        {
            Assert.Equal(30, GraphDataClient.GetStatementTimeout(Load("")));
        }

        [Fact]
        public void OmittedTimeoutFollowsDefaultCommandTimeoutChangedAfterLoading()
        {
            var statement = Load("");
            ModuleConfiguration.DefaultCommandTimeout = 45;
            Assert.Equal(45, GraphDataClient.GetStatementTimeout(statement));
        }

        [Fact]
        public void ExplicitZeroUsesMaxCommandTimeout()
        {
            Assert.Equal(300, GraphDataClient.GetStatementTimeout(Load(" timeout=\"0\"")));
        }

        [Fact]
        public void ExplicitTimeoutIsKeptAndClampedToMax()
        {
            Assert.Equal(60, GraphDataClient.GetStatementTimeout(Load(" timeout=\"60\"")));
            Assert.Equal(300, GraphDataClient.GetStatementTimeout(Load(" timeout=\"9999\"")));
        }

        [Fact]
        public void UnparsableTimeoutUsesDefault()
        {
            Assert.Equal(30, GraphDataClient.GetStatementTimeout(Load(" timeout=\"abc\"")));
        }
    }
}
