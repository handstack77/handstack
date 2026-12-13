using System.Net;

using HandStack.Web.Authorization;

using Microsoft.AspNetCore.Http;

using Xunit;

namespace Ack.Tests
{
    public class ModuleAuthorizationTests
    {
        private const string ConfiguredKey = "fixture-module-key-001";

        private static DefaultHttpContext CreateContext(string remoteAddress, string? localAddress = "192.0.2.1")
        {
            var context = new DefaultHttpContext();
            context.Connection.RemoteIpAddress = IPAddress.Parse(remoteAddress);
            if (localAddress != null)
            {
                context.Connection.LocalIpAddress = IPAddress.Parse(localAddress);
            }

            return context;
        }

        [Theory]
        [InlineData("127.0.0.1")]
        [InlineData("::1")]
        [InlineData("::ffff:127.0.0.1")]
        public void LoopbackRequestWithoutProxyHeaderIsAllowedWithoutKey(string remoteAddress)
        {
            var context = CreateContext(remoteAddress);

            Assert.True(ModuleAuthorization.IsAllowed(context, ConfiguredKey, []));
        }

        [Fact]
        public void RequestFromTheMachineOwnAddressIsAllowedWithoutKey()
        {
            var context = CreateContext("192.0.2.1", "192.0.2.1");

            Assert.True(ModuleAuthorization.IsAllowed(context, ConfiguredKey, []));
        }

        [Fact]
        public void RequestFromAnotherMachineWithoutKeyIsRejectedByDefault()
        {
            var context = CreateContext("203.0.113.9");

            Assert.False(ModuleAuthorization.IsAllowed(context, ConfiguredKey, []));
            Assert.False(ModuleAuthorization.IsAllowed(context, ConfiguredKey, null));
        }

        [Theory]
        [InlineData("X-Forwarded-For")]
        [InlineData("X-Forwarded-Host")]
        [InlineData("X-Forwarded-Proto")]
        [InlineData("Forwarded")]
        [InlineData("X-Real-IP")]
        [InlineData("X-Client-IP")]
        [InlineData("CF-Connecting-IP")]
        [InlineData("True-Client-IP")]
        [InlineData("Via")]
        public void LoopbackRequestThroughProxyHeaderNeedsKey(string headerName)
        {
            var context = CreateContext("127.0.0.1");
            context.Request.Headers[headerName] = "203.0.113.9";

            Assert.False(ModuleAuthorization.IsAllowed(context, ConfiguredKey, []));

            context.Request.Headers[ModuleAuthorization.AuthorizationKeyHeaderName] = ConfiguredKey;
            Assert.True(ModuleAuthorization.IsAllowed(context, ConfiguredKey, []));
        }

        [Fact]
        public void SameMachineAddressThroughProxyHeaderIsNotLocal()
        {
            var context = CreateContext("192.0.2.1", "192.0.2.1");
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.9";

            Assert.False(ModuleAuthorization.IsAllowed(context, ConfiguredKey, []));
        }

        [Fact]
        public void MatchingKeyHeaderIsAllowedFromAnotherMachine()
        {
            var context = CreateContext("203.0.113.9");
            context.Request.Headers[ModuleAuthorization.AuthorizationKeyHeaderName] = ConfiguredKey;

            Assert.True(ModuleAuthorization.IsAllowed(context, ConfiguredKey, []));
        }

        [Theory]
        [InlineData("wrong-key")]
        [InlineData("fixture-module-key-00")]
        [InlineData("fixture-module-key-0011")]
        [InlineData("HANDSTACKDHOSTNAME")]
        [InlineData("")]
        public void WrongKeyHeaderIsRejectedFromAnotherMachine(string requestKey)
        {
            var context = CreateContext("203.0.113.9");
            context.Request.Headers[ModuleAuthorization.AuthorizationKeyHeaderName] = requestKey;

            Assert.False(ModuleAuthorization.IsAllowed(context, ConfiguredKey, []));
        }

        [Fact]
        public void KeyInQueryStringIsNotAcceptedFromAnotherMachine()
        {
            var context = CreateContext("203.0.113.9");
            context.Request.QueryString = new QueryString("?AuthorizationKey=" + ConfiguredKey);

            Assert.False(ModuleAuthorization.IsAllowed(context, ConfiguredKey, []));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void EmptyConfiguredKeyNeverMatchesAnEmptyRequestKey(string? configuredKey)
        {
            var context = CreateContext("203.0.113.9");
            context.Request.Headers[ModuleAuthorization.AuthorizationKeyHeaderName] = "";

            Assert.False(ModuleAuthorization.IsAllowed(context, configuredKey, []));

            context.Request.Headers[ModuleAuthorization.AuthorizationKeyHeaderName] = "   ";
            Assert.False(ModuleAuthorization.IsAllowed(context, configuredKey, []));
        }

        [Theory]
        [InlineData("203.0.113.9", true)]
        [InlineData("203.0.113.10", false)]
        public void ListedClientAddressIsAllowedWithoutKey(string remoteAddress, bool expected)
        {
            var context = CreateContext(remoteAddress);

            Assert.Equal(expected, ModuleAuthorization.IsAllowed(context, ConfiguredKey, [" 203.0.113.9 ", "", "198.51.100.4"]));
        }

        [Fact]
        public void ExplicitWildcardAllowsEveryAddressOnlyWhenWildcardIsHonored()
        {
            var context = CreateContext("203.0.113.9");

            Assert.True(ModuleAuthorization.IsAllowed(context, ConfiguredKey, ["*"]));
            Assert.True(ModuleAuthorization.IsAllowed(context, ConfiguredKey, ["*"], allowWildcard: true));
            Assert.False(ModuleAuthorization.IsAllowed(context, ConfiguredKey, ["*"], allowWildcard: false));
        }

        [Fact]
        public void ExplicitAddressStillWorksWhenWildcardIsNotHonored()
        {
            var context = CreateContext("203.0.113.9");

            Assert.True(ModuleAuthorization.IsAllowed(context, ConfiguredKey, ["*", "203.0.113.9"], allowWildcard: false));
        }

        [Fact]
        public void ConfiguredKeyIsReturnedAsIs()
        {
            Assert.Equal(ConfiguredKey, ModuleAuthorization.ResolveAuthorizationKey(ConfiguredKey));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void BlankConfiguredKeyFallsBackToTheDerivedKey(string? configuredKey)
        {
            Assert.Equal(ModuleAuthorization.DeriveAuthorizationKey(), ModuleAuthorization.ResolveAuthorizationKey(configuredKey));
        }

        [Fact]
        public void DerivedKeyDependsOnHostAccessIDAndDoesNotRevealIt()
        {
            var first = ModuleAuthorization.DeriveAuthorizationKey("fixture-host-access-id-1");
            var again = ModuleAuthorization.DeriveAuthorizationKey("fixture-host-access-id-1");
            var other = ModuleAuthorization.DeriveAuthorizationKey("fixture-host-access-id-2");

            Assert.Equal(first, again);
            Assert.NotEqual(first, other);
            Assert.Equal(64, first.Length);
            Assert.DoesNotContain("fixture-host-access-id-1", first);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("HANDSTACK_HOSTACCESSID")]
        [InlineData(" handstack_hostaccessid ")]
        public void MissingOrPlaceholderHostAccessIDDoesNotProduceAPredictableKey(string? hostAccessID)
        {
            var key = ModuleAuthorization.DeriveAuthorizationKey(hostAccessID);

            Assert.Equal(64, key.Length);
            Assert.Equal(key, ModuleAuthorization.DeriveAuthorizationKey(hostAccessID));
            Assert.Equal(key, ModuleAuthorization.DeriveAuthorizationKey(null));
            Assert.NotEqual(ModuleAuthorization.DeriveAuthorizationKey("HANDSTACK_HOSTACCESSID_"), key);
            Assert.NotEqual("HANDSTACKDHOSTNAME", key);
        }
    }
}
