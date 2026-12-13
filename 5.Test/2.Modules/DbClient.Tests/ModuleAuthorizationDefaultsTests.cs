using System.Net;

using dbclient.Entity;
using dbclient.Extensions;

using HandStack.Web.Authorization;

using Microsoft.AspNetCore.Http;

using Newtonsoft.Json;

using Xunit;

namespace DbClient.Tests
{
    public class ModuleAuthorizationDefaultsTests
    {
        [Fact]
        public void ModuleConfigurationDoesNotAllowEveryAddressByDefault()
        {
            Assert.Empty(new ModuleConfig().AllowClientIP);
        }

        [Fact]
        public void ListedAddressesInModuleJsonAreNotMixedWithAWildcard()
        {
            var moduleConfig = JsonConvert.DeserializeObject<ModuleConfig>("{\"AllowClientIP\":[\"203.0.113.9\"]}");

            Assert.NotNull(moduleConfig);
            Assert.Equal(["203.0.113.9"], moduleConfig.AllowClientIP);
        }

        [Fact]
        public void OmittedAllowClientIPInModuleJsonStaysEmpty()
        {
            var moduleConfig = JsonConvert.DeserializeObject<ModuleConfig>("{}");

            Assert.NotNull(moduleConfig);
            Assert.Empty(moduleConfig.AllowClientIP);
        }

        [Fact]
        public void IsAllowAuthorizationFollowsTheSharedPolicy()
        {
            var previousKey = ModuleConfiguration.AuthorizationKey;
            var previousAllowClientIP = ModuleConfiguration.AllowClientIP;
            try
            {
                ModuleConfiguration.AuthorizationKey = "fixture-module-key-001";
                ModuleConfiguration.AllowClientIP = [];

                var remote = new DefaultHttpContext();
                remote.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.9");
                Assert.False(remote.IsAllowAuthorization());

                remote.Request.Headers[ModuleAuthorization.AuthorizationKeyHeaderName] = "fixture-module-key-001";
                Assert.True(remote.IsAllowAuthorization());

                var local = new DefaultHttpContext();
                local.Connection.RemoteIpAddress = IPAddress.Loopback;
                Assert.True(local.IsAllowAuthorization());

                local.Request.Headers["X-Forwarded-For"] = "203.0.113.9";
                Assert.False(local.IsAllowAuthorization());
            }
            finally
            {
                ModuleConfiguration.AuthorizationKey = previousKey;
                ModuleConfiguration.AllowClientIP = previousAllowClientIP;
            }
        }
    }
}
