using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using graphclient.Extensions;

using Serilog;
using Serilog.Core;
using Serilog.Events;

using Xunit;

namespace GraphClient.Tests
{
    public class StatementBodyTests : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "graphclient-body-" + Guid.NewGuid().ToString("N"));

        public StatementBodyTests()
        {
            Directory.CreateDirectory(directory);
        }

        public void Dispose()
        {
            Directory.Delete(directory, true);
        }

        private sealed class ListSink : ILogEventSink
        {
            public List<LogEvent> Events { get; } = [];

            public void Emit(LogEvent logEvent)
            {
                Events.Add(logEvent);
            }
        }

        private string Write(string commands)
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
                {commands}
                    </commands>
                </mapper>
                """);
            return path;
        }

        private static ILogger Logger(ListSink sink) => new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();

        [Fact]
        public void ComparisonOperatorsAndArrowsInCDataAreKeptAsWritten()
        {
            var path = Write("""
                <statement id="GT01" seq="0" use="Y" timeout="30">
                    <![CDATA[
                MATCH (a:Person)-[:ACTED_IN]->(m:Movie)
                WHERE m.released >= $from AND m.released < $to AND m.title <> 'A & B'
                RETURN m.title AS title
                    ]]>
                    <param id="from" value="1990" />
                </statement>
                """);
            var statement = Assert.Single(GraphMapper.LoadStatementMapsFromFile(path, Logger(new ListSink())));
            Assert.Contains("-[:ACTED_IN]->(m:Movie)", statement.Cypher);
            Assert.Contains("m.released >= $from AND m.released < $to AND m.title <> 'A & B'", statement.Cypher);
            Assert.DoesNotContain("&gt;", statement.Cypher);
            Assert.DoesNotContain("&lt;", statement.Cypher);
            Assert.DoesNotContain("&amp;", statement.Cypher);
            Assert.DoesNotContain("<param", statement.Cypher);
        }

        [Fact]
        public void EntitiesWrittenWithoutCDataAreRestored()
        {
            var path = Write("""
                <statement id="GT03" seq="0" use="Y" timeout="30">
                    MATCH (m:Movie) WHERE m.released &gt;= 1990 AND m.title &lt;&gt; 'A &amp; B' RETURN m
                </statement>
                """);
            var statement = Assert.Single(GraphMapper.LoadStatementMapsFromFile(path, Logger(new ListSink())));
            Assert.Equal("MATCH (m:Movie) WHERE m.released >= 1990 AND m.title <> 'A & B' RETURN m", statement.Cypher);
        }

        [Fact]
        public void OutputMetaAndCommentsAreNotPartOfCypherButOutputMetaIsStillRead()
        {
            var path = Write("""
                <statement id="GT02" seq="0" use="Y" timeout="30">
                    <!-- explanatory comment -->
                    <![CDATA[
                RETURN 1 AS one
                    ]]>
                    <outputmeta value="one:int|4;" />
                    <outputmeta value="two:string|10;" />
                </statement>
                """);
            var statement = Assert.Single(GraphMapper.LoadStatementMapsFromFile(path, Logger(new ListSink())));
            Assert.Equal("RETURN 1 AS one", statement.Cypher);
            Assert.Equal(["one:int|4;", "two:string|10;"], statement.OutputMetas);
        }

        [Fact]
        public void CDataMarkersAreNotPartOfCypher()
        {
            var statementElement = XElement.Parse("<statement><![CDATA[MATCH (n) WHERE n.age > 20 RETURN n]]><param id=\"a\" /></statement>");
            Assert.Equal("MATCH (n) WHERE n.age > 20 RETURN n", GraphMapper.GetStatementBody(statementElement));
        }

        [Fact]
        public void UnknownChildElementIsExcludedFromCypherAndWarned()
        {
            var sink = new ListSink();
            var path = Write("""
                <statement id="GT04" seq="0" use="Y" timeout="30">
                    <![CDATA[RETURN 1 AS one]]>
                    <foreach collection="items">UNKNOWN TEXT</foreach>
                </statement>
                """);
            var statement = Assert.Single(GraphMapper.LoadStatementMapsFromFile(path, Logger(sink)));
            Assert.Equal("RETURN 1 AS one", statement.Cypher);
            var warning = Assert.Single(sink.Events, item => item.Level == LogEventLevel.Warning);
            Assert.Contains("foreach", warning.RenderMessage());
        }
    }
}
