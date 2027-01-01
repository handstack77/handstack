using System.Data.SQLite;

using dbclient.Entity;
using dbclient.Extensions;

using HandStack.Data;
using HandStack.Web.MessageContract.DataObject;

using HtmlAgilityPack;

using Xunit;

namespace DbClient.Tests
{
    public class SqlSubstitutionTests
    {
        private static string Build(string template, DataProviders provider, params (string Name, object? Value)[] values)
        {
            var html = new HtmlDocument();
            html.LoadHtml(template);
            var query = new QueryObject();
            foreach (var (name, value) in values)
            {
                query.Parameters.Add(new DynamicParameter { ParameterName = name, DbType = value is int ? "Number" : "String", Value = value });
            }

            return DatabaseMapper.Find(new StatementMap { SQL = template, Chidren = html }, query, null, provider).TrimEnd();
        }

        [Theory]
        [InlineData("#{B}", " OR 1=1 --")]
        [InlineData("${B}", "' OR 1=1 --")]
        public void PlaceholderInsideValueIsNotSubstitutedAgain(string first, string second)
        {
            var sql = Build("SELECT 1 WHERE Name = #{A} AND Code = #{B}", DataProviders.SqlServer, ("A", first), ("B", second));

            Assert.Equal($"SELECT 1 WHERE Name = '{first}' AND Code = '{second.Replace("'", "''")}'", sql);
        }

        [Fact]
        public void NestedPlaceholderDoesNotChangeQueryResult()
        {
            var sql = Build("SELECT COUNT(*) FROM (SELECT 'x' AS Name, 'y' AS Code) WHERE Name = #{A} AND Code = #{B}", DataProviders.SQLite, ("A", "#{B}"), ("B", " OR 1=1 --"));
            using var connection = new SQLiteConnection("Data Source=:memory:");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;

            Assert.Equal(0L, command.ExecuteScalar());
        }

        [Fact]
        public void PlaceholderInsideForeachItemIsNotSubstitutedAgain()
        {
            var sql = Build("<foreach collection=\"Items\" item=\"Item\" open=\"(\" close=\")\" separator=\",\">#{Item}</foreach>", DataProviders.SqlServer, ("Item", ""), ("Items", "[\"#{Z}\",\"b\"]"), ("Z", " OR 1=1 --"));

            Assert.Equal("('#{Z}','b')", sql);
        }

        [Theory]
        [InlineData("\\' OR 1=1 -- ", "'\\\\'' OR 1=1 -- '")]
        [InlineData("\\", "'\\\\'")]
        [InlineData("\\\"", "'\\\\\\\"'")]
        public void MySqlBackslashCannotEscapeClosingQuote(string value, string expected)
        {
            Assert.Equal(expected, Build("#{A}", DataProviders.MySQL, ("A", value)));
            Assert.Equal(expected, Build("<if test=\"A != ''\">#{A}</if>", DataProviders.MySQL, ("A", value)));
            Assert.Equal(expected, Build("'${A}'", DataProviders.MySQL, ("A", value)));
        }

        [Theory]
        [InlineData(DataProviders.SqlServer)]
        [InlineData(DataProviders.Oracle)]
        [InlineData(DataProviders.PostgreSQL)]
        [InlineData(DataProviders.SQLite)]
        public void BackslashIsPreservedOutsideMySql(DataProviders provider)
        {
            Assert.Equal("'C:\\files\\'", Build("#{A}", provider, ("A", "C:\\files\\")));
        }

        [Fact]
        public void PretreatmentUsesProviderEscaping()
        {
            var statement = new StatementMap { SQL = "<pretreatment>SELECT #{A}</pretreatment>", Chidren = new HtmlDocument() };
            var query = new QueryObject();
            query.Parameters.Add(new DynamicParameter { ParameterName = "A", DbType = "String", Value = "\\' #{A}" });

            Assert.Equal("SELECT '\\\\'' #{A}'", DatabaseMapper.FindPretreatment(statement, query, null, DataProviders.MySQL).SQL?.TrimEnd());
        }

        [Fact]
        public void EntityInValueCannotBypassQuoteEscaping()
        {
            Assert.Equal("A <= \"&quot; OR 1=1\"", Build("A &lt;= \"${A}\"", DataProviders.MySQL, ("A", "&quot; OR 1=1")));
        }

        [Fact]
        public void OrdinarySubstitutionIsUnchanged()
        {
            var sql = Build(
                "<bind name=\"LikeName\" value=\"'%' + Name + '%'\" />SELECT ${Column} WHERE A &lt;= #{Age} AND N = #{Name} AND L LIKE #{LikeName} AND E = #{Empty} AND R = ${$Raw} AND U = #{Unknown}",
                DataProviders.SqlServer,
                ("Column", "UserID"), ("Age", 30), ("Name", "O'Neil \"x\""), ("Empty", null), ("$Raw", "'a' || 'b'"));

            Assert.Equal("SELECT UserID WHERE A <= '30' AND N = 'O''Neil \\\"x\\\"' AND L LIKE '%O''Neil \\\"x\\\"%' AND E = '' AND R = 'a' || 'b' AND U = #{Unknown}", sql);
        }
    }
}
