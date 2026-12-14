using System.Net;

using HandStack.Web;
using HandStack.Web.Authorization;
using HandStack.Web.Extensions;

using Microsoft.AspNetCore.Http;

using Xunit;

namespace Ack.Tests
{
    public class ClientAddressTests
    {
        private static DefaultHttpContext CreateContext(string remoteAddress, string? forwardedFor = null)
        {
            var context = new DefaultHttpContext();
            context.Connection.RemoteIpAddress = IPAddress.Parse(remoteAddress);
            context.Connection.LocalIpAddress = IPAddress.Parse("192.0.2.1");
            if (forwardedFor != null)
            {
                context.Request.Headers["X-Forwarded-For"] = forwardedFor;
                context.Request.Headers["REMOTE_ADDR"] = forwardedFor;
            }

            return context;
        }

        [Fact]
        public void ForwardedForHeaderNeverReplacesTheConnectionAddress()
        {
            var context = CreateContext("203.0.113.9", "10.0.0.1");

            Assert.Equal("203.0.113.9", context.GetRemoteIpAddress());
            Assert.Equal("203.0.113.9", context.GetRemoteIpAddress(true));
        }

        [Theory]
        [InlineData("2001:db8::a00:1", "2001:db8::a00:1")]
        [InlineData("::ffff:10.0.0.1", "10.0.0.1")]
        public void OnlyMappedAddressesAreReadAsIPv4(string remoteAddress, string expected)
        {
            var context = CreateContext(remoteAddress);

            Assert.Equal(expected, context.GetRemoteIpAddress());
            Assert.Equal(expected, WithOnlyIPFilter.NormalizeIPAddress(remoteAddress));
        }

        [Fact]
        public void TrustedProxyShortcutAppliesOnlyToTheConnectionAddress()
        {
            var spoofed = CreateContext("203.0.113.9", "198.51.100.1");
            var proxy = CreateContext("198.51.100.1");

            Assert.Equal("203.0.113.9", spoofed.GetRemoteIpAddress("10.0.0.1", "198.51.100.1"));
            Assert.Equal("10.0.0.1", proxy.GetRemoteIpAddress("10.0.0.1", "198.51.100.1"));
        }

        [Fact]
        public void IpAllowListRejectsSpoofedHeaderAndAllowsSameMachine()
        {
            var original = GlobalConfiguration.WithOnlyIPs.ToArray();
            try
            {
                GlobalConfiguration.WithOnlyIPs.Clear();
                GlobalConfiguration.WithOnlyIPs.Add("10.0.0.1");

                Assert.False(WithOnlyIPFilter.IsAllowed(CreateContext("203.0.113.9", "10.0.0.1")));
                Assert.True(WithOnlyIPFilter.IsAllowed(CreateContext("10.0.0.1")));
                Assert.False(WithOnlyIPFilter.IsAllowed(CreateContext("2001:db8::a00:1")));
                Assert.True(WithOnlyIPFilter.IsAllowed(CreateContext("127.0.0.1")));
                Assert.False(WithOnlyIPFilter.IsAllowed(CreateContext("127.0.0.1", "203.0.113.9")));
            }
            finally
            {
                GlobalConfiguration.WithOnlyIPs.Clear();
                GlobalConfiguration.WithOnlyIPs.AddRange(original);
            }
        }

        [Fact]
        public void RewrittenForwardedRequestIsNotTreatedAsLocal()
        {
            var context = CreateContext("127.0.0.1");
            context.Request.Headers["X-Original-For"] = "127.0.0.1:5000";

            Assert.False(ModuleAuthorization.IsLocalDirectRequest(context));
        }
    }
}
