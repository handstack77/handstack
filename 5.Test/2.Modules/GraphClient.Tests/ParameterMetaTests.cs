using System.Collections.Generic;

using graphclient.DataClient;
using graphclient.Entity;

using HandStack.Web.MessageContract.DataObject;

using Xunit;

namespace GraphClient.Tests
{
    public class ParameterMetaTests
    {
        private static GraphQueryPlan Plan(List<GraphStatementParameter> metas, params DynamicParameter[] given)
        {
            var queryObject = new QueryObject { QueryID = "HDS|ZZP|GZZ010|LG0100" };
            queryObject.Parameters.AddRange(given);
            return new GraphQueryPlan(queryObject, new GraphStatementMap { Parameters = metas }, new GraphDataSourceMap());
        }

        [Fact]
        public void MissingParameterGetsDefaultValue()
        {
            var plan = Plan([new GraphStatementParameter { Name = "$limit", DefaultValue = "10" }]);

            Assert.True(GraphDataClient.ApplyStatementParameterMetas(plan, out var errorMessage));
            Assert.Equal(string.Empty, errorMessage);
            Assert.Equal("10", Assert.Single(plan.QueryObject.Parameters).Value);
        }

        [Fact]
        public void BlankParameterIsReplacedByDefaultValueButGivenValueIsKept()
        {
            var plan = Plan(
                [new GraphStatementParameter { Name = "limit", DefaultValue = "10" }, new GraphStatementParameter { Name = "name", DefaultValue = "x" }],
                new DynamicParameter { ParameterName = "limit", Value = "" },
                new DynamicParameter { ParameterName = "name", Value = "kept" });

            Assert.True(GraphDataClient.ApplyStatementParameterMetas(plan, out _));
            Assert.Equal("10", plan.QueryObject.Parameters[0].Value);
            Assert.Equal("kept", plan.QueryObject.Parameters[1].Value);
        }

        [Fact]
        public void RequiredParameterWithoutValueOrDefaultFails()
        {
            var plan = Plan([new GraphStatementParameter { Name = "id", IsRequired = true }]);

            Assert.False(GraphDataClient.ApplyStatementParameterMetas(plan, out var errorMessage));
            Assert.Contains("id", errorMessage);
        }

        [Fact]
        public void RequiredParameterWithValueSucceeds()
        {
            var plan = Plan([new GraphStatementParameter { Name = "id", IsRequired = true }], new DynamicParameter { ParameterName = "id", Value = "7" });

            Assert.True(GraphDataClient.ApplyStatementParameterMetas(plan, out _));
        }
    }
}
