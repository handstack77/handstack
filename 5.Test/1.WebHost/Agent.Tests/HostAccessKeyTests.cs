using System;
using System.Security.Cryptography;
using System.Text;

using agent.Security;

using Microsoft.Win32;

using Xunit;

namespace Agent.Tests
{
    public class HostAccessKeyTests
    {
        private static string Sha256Hex(string value)
        {
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        }

        private static string? Fail()
        {
            throw new InvalidOperationException("provider must not be called");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("HANDSTACK_HOSTACCESSID")]
        [InlineData("4d2f73707f482aa69580e637aef4f420a6149847b71696deb08b786114b1576b")]
        public void EmptyPlaceholderAndPublicConstantHashAreDerivedFromMachineId(string? configured)
        {
            var key = HostAccessKey.Resolve(configured, () => "fixture-machine-id", Fail);

            Assert.True(HostAccessKey.UsesDerivedKey(configured));
            Assert.Equal(Sha256Hex("fixture-machine-id"), key);
            Assert.NotEqual(Sha256Hex("HANDSTACK_HOSTACCESSID"), key);
        }

        [Fact]
        public void ConfiguredKeyIsUsedAsIs()
        {
            var configured = Sha256Hex("fixture-host-access-id");

            Assert.False(HostAccessKey.UsesDerivedKey(configured));
            Assert.Equal(configured, HostAccessKey.Resolve(configured, Fail, Fail));
        }

        [Fact]
        public void MachineIdIsTrimmed()
        {
            Assert.Equal(Sha256Hex("fixture-machine-id"), HostAccessKey.Resolve("", () => " fixture-machine-id\n", Fail));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData("HANDSTACK_HOSTACCESSID")]
        public void UnusableMachineIdFallsBackToHostName(string? machineId)
        {
            var key = HostAccessKey.Resolve("", () => machineId, () => "fixture-host");

            Assert.Equal(Sha256Hex("fixture-host"), key);
        }

        [Fact]
        public void FailingMachineIdProviderFallsBackToHostName()
        {
            var key = HostAccessKey.Resolve("", () => throw new UnauthorizedAccessException(), () => "fixture-host");

            Assert.Equal(Sha256Hex("fixture-host"), key);
        }

        [Fact]
        public void NoUsableIdentifierYieldsEmptyKey()
        {
            Assert.Equal(string.Empty, HostAccessKey.Resolve("", () => null, () => " "));
            Assert.Equal(string.Empty, HostAccessKey.Resolve("", () => "HANDSTACK_HOSTACCESSID", () => "HANDSTACK_HOSTACCESSID"));
        }

        [Fact]
        public void WindowsMachineGuidIsUsedWithDefaultProviders()
        {
            if (OperatingSystem.IsWindows() == false)
            {
                return;
            }

            using var cryptographyKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            var machineGuid = cryptographyKey?.GetValue("MachineGuid")?.ToString();
            Assert.False(string.IsNullOrWhiteSpace(machineGuid));
            Assert.Equal(Sha256Hex(machineGuid!), HostAccessKey.Resolve(""));
        }
    }
}
