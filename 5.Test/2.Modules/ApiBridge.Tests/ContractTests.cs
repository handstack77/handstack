using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

using apibridge.Entity;
using apibridge.Extensions;

using Newtonsoft.Json.Linq;

using Xunit;

namespace ApiBridge.Tests
{
    public class ContractTests
    {
        private static List<BridgeMap> Parse(string commands, out List<string> errors, string header = "<server>sample-api</server>")
        {
            var document = XDocument.Parse($"<mapper xmlns=\"contract.xsd\"><header><application>HDS</application><project>ABC</project><transaction>ABC010</transaction>{header}</header><commands>{commands}</commands></mapper>");
            return BridgeMapper.ParseBridgeDocument(document, "", "", "", DateTime.Now, out errors);
        }

        [Fact]
        public void RequestContractIsParsedWithQueryID()
        {
            var maps = Parse("""
                <request id="LA01" seq="0" desc="목록">
                    <method>get</method>
                    <path>/api/items/{@ItemID}</path>
                    <querystrings><value id="q">{@Keyword}</value></querystrings>
                    <headers><header id="Accept">application/json</header></headers>
                    <body type="json">{ "name": {#Name} }</body>
                    <output type="Grid" path="data.rows" />
                    <param id="@ItemID" type="Int32" required="true" />
                </request>
                """, out var errors);

            Assert.Empty(errors);
            var map = Assert.Single(maps);
            Assert.Equal("HDS|ABC|ABC010|LA0100", map.QueryID);
            Assert.True(map.Use);
            Assert.Equal("GET", map.Method);
            Assert.Equal("sample-api", map.ServerID);
            Assert.Equal("{@Keyword}", map.QueryStrings["q"]);
            Assert.Equal("data.rows", Assert.Single(map.Outputs).Path);
            Assert.True(Assert.Single(map.Parameters).Required);
        }

        [Theory]
        [InlineData("http://evil.example/api")]
        [InlineData("//evil.example/api")]
        [InlineData("/admin/stop")]
        [InlineData("/health/ready")]
        [InlineData("/api/../admin/stop")]
        [InlineData("api/items")]
        public void RequestPathOutsideServerBusinessApiIsRejected(string path)
        {
            var maps = Parse($"<request id=\"LA01\" seq=\"0\"><method>GET</method><path>{path}</path></request>", out var errors);
            Assert.Empty(maps);
            Assert.NotEmpty(errors);
        }

        [Fact]
        public void UnknownMethodIsRejected()
        {
            var maps = Parse("<request id=\"LA01\" seq=\"0\"><method>TRACE</method><path>/api/items</path></request>", out var errors);
            Assert.Empty(maps);
            Assert.NotEmpty(errors);
        }

        [Fact]
        public void ManagementListNeedsNoServerAndOtherActionsDefaultToServerIDParameter()
        {
            var maps = Parse("""
                <management id="LA01" seq="0" action="list" />
                <management id="MA01" seq="0" action="START" />
                <management id="MA02" seq="0" action="shutdown" />
                """, out var errors, header: "");

            Assert.Equal(2, maps.Count);
            Assert.Equal("", maps.Single(item => item.ID == "LA01").ServerID);
            var start = maps.Single(item => item.ID == "MA01");
            Assert.Equal("start", start.Action);
            Assert.Equal("{@ServerID}", start.ServerID);
            Assert.Single(errors);
        }

        [Fact]
        public void HeaderUseFlagDisablesWholeContract()
        {
            var maps = Parse("<request id=\"LA01\" seq=\"0\"><method>GET</method><path>/api/items</path></request>", out _, header: "<server>sample-api</server><use>N</use>");
            Assert.Empty(maps);
        }

        [Theory]
        [InlineData("", true, true)]
        [InlineData("", false, false)]
        [InlineData("Y", false, true)]
        [InlineData("n", true, false)]
        [InlineData("true", false, true)]
        public void FlagsKeepDefaultWhenAttributeIsMissing(string value, bool defaultValue, bool expected)
        {
            Assert.Equal(expected, BridgeMapper.ToFlag(value, defaultValue));
        }

        [Fact]
        public void PathTemplateIsUrlEncodedAndJsonTemplateIsEscaped()
        {
            var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["ItemID"] = "../admin",
                ["Name"] = "따옴표 \" 와 \\ 줄\n바꿈",
                ["Empty"] = null
            };

            var path = TemplateBinder.Apply("/api/items/{@ItemID}", parameters, TemplateTarget.PathSegment);
            Assert.Equal("/api/items/..%2Fadmin", path);
            Assert.False(BridgePathPolicy.TryNormalizePath(path, out _, out _));

            var body = TemplateBinder.Apply("{ \"name\": {#Name}, \"empty\": {#Empty} }", parameters, TemplateTarget.Json);
            var json = JObject.Parse(body);
            Assert.Equal("따옴표 \" 와 \\ 줄\n바꿈", json.Value<string>("name"));
            Assert.Equal(JTokenType.Null, json["empty"]!.Type);
        }

        [Fact]
        public void EncodedDotSegmentInPathTemplateIsRejectedAfterBinding()
        {
            var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["ItemID"] = ".." };
            var path = TemplateBinder.Apply("/api/items/{@ItemID}/x", parameters, TemplateTarget.PathSegment);
            Assert.False(BridgePathPolicy.TryNormalizePath(path, out _, out _));
        }

        [Fact]
        public void ParameterObjectUsesDeclaredTypes()
        {
            var maps = new[]
            {
                new BridgeParameterMap { Name = "@Count", DbType = "Int32" },
                new BridgeParameterMap { Name = "@Rate", DbType = "Decimal" },
                new BridgeParameterMap { Name = "@Done", DbType = "Boolean" },
                new BridgeParameterMap { Name = "@Title", DbType = "String" }
            };
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["Count"] = "3", ["Rate"] = "1.5", ["Done"] = "Y", ["Title"] = "a" };

            var result = TemplateBinder.BuildParameterObject(maps, values);
            Assert.Equal(JTokenType.Integer, result["Count"]!.Type);
            Assert.Equal(1.5m, result.Value<decimal>("Rate"));
            Assert.True(result.Value<bool>("Done"));
            Assert.Equal("a", result.Value<string>("Title"));
        }
    }
}
