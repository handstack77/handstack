using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;

using apibridge.DataClient;
using apibridge.Entity;
using apibridge.Extensions;
using apibridge.Services;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Xunit;

namespace ApiBridge.Tests
{
    public class ServerDefinitionTests
    {
        [Fact]
        public void ProcessDefinitionComputesLoopbackBaseUrl()
        {
            var definition = new ApiServerDefinition { ServerID = "sample-api", WorkingDirectory = "sample", Port = 5180, BindAddress = "0.0.0.0" };
            var errors = new List<string>();
            Assert.True(ApiServerRegistry.Validate(definition, "sample-api", errors), string.Join(", ", errors));
            Assert.Equal("http://127.0.0.1:5180", definition.ResolvedBaseUrl);
        }

        [Fact]
        public void ServerIDMustMatchFileName()
        {
            var definition = new ApiServerDefinition { ServerID = "other-api", WorkingDirectory = "sample", Port = 5180 };
            var errors = new List<string>();
            Assert.False(ApiServerRegistry.Validate(definition, "sample-api", errors));
        }

        [Theory]
        [InlineData("")]
        [InlineData("ftp://127.0.0.1:21")]
        [InlineData("http://127.0.0.1:5180/api")]
        [InlineData("not-a-url")]
        public void ExternalDefinitionNeedsPathlessHttpBaseUrl(string baseUrl)
        {
            var definition = new ApiServerDefinition { ServerID = "sample-api", ManagementMode = "External", BaseUrl = baseUrl };
            var errors = new List<string>();
            Assert.False(ApiServerRegistry.Validate(definition, "sample-api", errors));
        }

        [Fact]
        public void ProcessDefinitionNeedsPortAndWorkingDirectory()
        {
            var definition = new ApiServerDefinition { ServerID = "sample-api" };
            var errors = new List<string>();
            Assert.False(ApiServerRegistry.Validate(definition, "sample-api", errors));
            Assert.True(errors.Count >= 2);
        }

        [Theory]
        [InlineData("/admin/")]
        [InlineData("/health")]
        [InlineData("api/")]
        public void RelayPrefixCannotTargetManagementPaths(string prefix)
        {
            var definition = new ApiServerDefinition { ServerID = "sample-api", ManagementMode = "External", BaseUrl = "http://127.0.0.1:5180", RelayPathPrefixes = [prefix] };
            var errors = new List<string>();
            Assert.False(ApiServerRegistry.Validate(definition, "sample-api", errors));
        }

        [Fact]
        public void UnknownModeValuesAreRejected()
        {
            var definition = new ApiServerDefinition { ServerID = "sample-api", ManagementMode = "Docker", WorkingDirectory = "sample", Port = 5180 };
            var errors = new List<string>();
            Assert.False(ApiServerRegistry.Validate(definition, "sample-api", errors));
        }

        [Fact]
        public void AdminTokenIsNeverIncludedInSnapshotsOrOperationResults()
        {
            const string token = "unit-test-admin-token-value";
            var directory = Path.Combine(Path.GetTempPath(), "apibridge-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var filePath = Path.Combine(directory, "redaction-api.json");
                File.WriteAllText(filePath, JsonConvert.SerializeObject(new
                {
                    ServerID = "redaction-api",
                    ManagementMode = "External",
                    BaseUrl = "http://127.0.0.1:9",
                    AdminToken = token
                }));

                Assert.True(ApiServerRegistry.ReloadFile(filePath, Serilog.Core.Logger.None));
                using var supervisor = new ApiServerSupervisor(new NullHttpClientFactory(), Serilog.Core.Logger.None);
                var snapshot = supervisor.GetSnapshot("redaction-api");
                Assert.NotNull(snapshot);
                Assert.DoesNotContain(token, JsonConvert.SerializeObject(snapshot));
                Assert.DoesNotContain(token, JsonConvert.SerializeObject(supervisor.GetSnapshots()));
                Assert.Null(typeof(ApiServerSnapshot).GetProperty("AdminToken"));
                Assert.Null(typeof(ServerOperationResult).GetProperty("AdminToken"));
            }
            finally
            {
                File.Delete(Path.Combine(directory, "redaction-api.json"));
                ApiServerRegistry.ReloadFile(Path.Combine(directory, "redaction-api.json"), Serilog.Core.Logger.None);
                Directory.Delete(directory, true);
            }
        }

        private sealed class NullHttpClientFactory : IHttpClientFactory
        {
            public HttpClient CreateClient(string name)
            {
                return new HttpClient();
            }
        }
    }

    public class ResponseMappingTests
    {
        [Fact]
        public void ArrayBecomesRowsAndNestedValuesBecomeJsonText()
        {
            var token = JToken.Parse("""{ "data": { "rows": [ { "id": 1, "rate": 1.5, "done": true, "tags": ["a"], "owner": { "name": "x" } }, { "id": 2, "extra": "late" } ] } }""");
            var table = ResponseMapper.ToTable(ResponseMapper.SelectPath(token, "data.rows"));

            Assert.Equal(2, table.Rows.Count);
            Assert.Equal(["id", "rate", "done", "tags", "owner", "extra"], table.Columns);
            Assert.Equal("[\"a\"]", table.Rows[0].Value<string>("tags"));
            Assert.Equal("{\"name\":\"x\"}", table.Rows[0].Value<string>("owner"));
            Assert.Equal("id:number;rate:numeric;done:bool;tags:string;owner:string;extra:string;", table.ToMeta());

            var grid = table.ToGridValue();
            Assert.Equal(JTokenType.Null, grid[1]!["rate"]!.Type);
        }

        [Fact]
        public void ObjectBecomesSingleRowAndPrimitiveBecomesValueColumn()
        {
            var form = ResponseMapper.ToTable(JToken.Parse("""{ "id": 7, "title": "t" }""")).ToFormValue();
            Assert.Equal(7, form.Value<int>("id"));

            var primitive = ResponseMapper.ToTable(JToken.Parse("[1, 2, 3]"));
            Assert.Equal([ResponseMapper.ValueColumnName], primitive.Columns);
            Assert.Equal(3, primitive.Rows.Count);
        }

        [Fact]
        public void MissingPathProducesEmptyTable()
        {
            var table = ResponseMapper.ToTable(ResponseMapper.SelectPath(JToken.Parse("""{ "a": 1 }"""), "b.c"));
            Assert.Empty(table.Rows);
            Assert.Equal("", table.ToMeta());
            Assert.Empty(table.ToFormValue());
        }

        [Fact]
        public void ErrorMessagePrefersErrorField()
        {
            var content = """{ "error": "title은 비워 둘 수 없습니다." }""";
            Assert.Equal("title은 비워 둘 수 없습니다.", BridgeDataClient.ExtractErrorMessage(BridgeDataClient.ParseContent(content, "application/json"), content));
            Assert.Equal("plain", BridgeDataClient.ExtractErrorMessage(BridgeDataClient.ParseContent("plain", "text/plain"), "plain"));
        }
    }
}
