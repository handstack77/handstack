using apibridge.Entity;
using apibridge.Extensions;

using Xunit;

namespace ApiBridge.Tests
{
    public class RelayPolicyTests
    {
        private static ApiServerDefinition CreateDefinition(params string[] prefixes)
        {
            return new ApiServerDefinition
            {
                ServerID = "sample-api",
                RelayPathPrefixes = [.. prefixes]
            };
        }

        [Theory]
        [InlineData("/api/todos")]
        [InlineData("/api/todos/1/done")]
        [InlineData("/api")]
        [InlineData("/api/%EA%B0%80")]
        public void AllowedPrefixPathIsRelayed(string path)
        {
            Assert.True(BridgePathPolicy.IsAllowedRelayPath(CreateDefinition("/api/"), path, out _, out var error), error);
        }

        [Theory]
        [InlineData("/admin/status")]
        [InlineData("/ADMIN/stop")]
        [InlineData("/%61dmin/status")]
        [InlineData("/health/ready")]
        [InlineData("/api/../admin/status")]
        [InlineData("/api/%2e%2e/admin/status")]
        [InlineData("/api/%2E%2E/admin/status")]
        [InlineData("/api/./todos")]
        [InlineData("//evil.example/api")]
        [InlineData("/api/todos\\..\\admin")]
        [InlineData("http://evil.example/api/todos")]
        [InlineData("api/todos")]
        [InlineData("/api/%zz")]
        [InlineData("/apix/todos")]
        [InlineData("/")]
        public void ReservedOrEscapingPathIsRejected(string path)
        {
            Assert.False(BridgePathPolicy.IsAllowedRelayPath(CreateDefinition("/api/"), path, out _, out _));
        }

        [Fact]
        public void EmptyRelayPrefixListRejectsEveryPath()
        {
            Assert.False(BridgePathPolicy.IsAllowedRelayPath(CreateDefinition(), "/api/todos", out _, out _));
        }

        [Fact]
        public void ReservedPrefixCannotBeOpenedByRelayPrefix()
        {
            Assert.False(BridgePathPolicy.IsAllowedRelayPath(CreateDefinition("/"), "/admin/status", out _, out _));
        }

        [Theory]
        [InlineData("Host")]
        [InlineData("Cookie")]
        [InlineData("AuthorizationKey")]
        [InlineData("X-Admin-Token")]
        [InlineData("x-api-key")]
        [InlineData("X-HandStack-GlobalID")]
        [InlineData("X-Forwarded-For")]
        [InlineData("Forwarded")]
        [InlineData("Connection")]
        [InlineData("Transfer-Encoding")]
        public void SensitiveAndHopByHopRequestHeadersAreBlocked(string header)
        {
            Assert.True(BridgePathPolicy.IsBlockedRequestHeader(header));
        }

        [Theory]
        [InlineData("Content-Type")]
        [InlineData("Accept")]
        [InlineData("Authorization")]
        public void BusinessRequestHeadersArePassed(string header)
        {
            Assert.False(BridgePathPolicy.IsBlockedRequestHeader(header));
        }

        [Fact]
        public void SetCookieResponseHeaderIsBlocked()
        {
            Assert.True(BridgePathPolicy.IsBlockedResponseHeader("Set-Cookie"));
            Assert.False(BridgePathPolicy.IsBlockedResponseHeader("Content-Type"));
        }

        [Theory]
        [InlineData("todo-api", true)]
        [InlineData("Todo_API2", true)]
        [InlineData("../todo", false)]
        [InlineData("todo/api", false)]
        [InlineData("", false)]
        [InlineData("todo api", false)]
        public void ServerIDFormatIsEnforced(string serverID, bool expected)
        {
            Assert.Equal(expected, BridgePathPolicy.IsValidServerID(serverID));
        }
    }
}
