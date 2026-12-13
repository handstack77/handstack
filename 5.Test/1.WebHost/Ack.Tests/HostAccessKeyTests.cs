using System;
using System.Security.Cryptography;
using System.Text;

using ack.Security;

using Xunit;

namespace Ack.Tests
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
        [InlineData(" handstack_hostaccessid ")]
        public void PlaceholderValuesAreDerivedFromMachineIdAndNeverFromPublicConstants(string? configured)
        {
            var key = HostAccessKey.Derive(configured, () => "fixture-machine-id", Fail);

            Assert.True(HostAccessKey.IsPlaceholder(configured));
            Assert.Equal(Sha256Hex("fixture-machine-id"), key);
            Assert.NotEqual(Sha256Hex("HANDSTACK_HOSTACCESSID"), key);
            Assert.NotEqual(Sha256Hex(string.Empty), key);
        }

        [Fact]
        public void CustomValueIsHashedWithoutReadingMachineId()
        {
            var key = HostAccessKey.Derive("fixture-host-access-id", Fail, Fail);

            Assert.False(HostAccessKey.IsPlaceholder("fixture-host-access-id"));
            Assert.Equal(Sha256Hex("fixture-host-access-id"), key);
        }

        [Fact]
        public void MachineIdIsTrimmed()
        {
            Assert.Equal(Sha256Hex("fixture-machine-id"), HostAccessKey.Derive("", () => " fixture-machine-id\n", Fail));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData("HANDSTACK_HOSTACCESSID")]
        public void UnusableMachineIdFallsBackToHostName(string? machineId)
        {
            var key = HostAccessKey.Derive("", () => machineId, () => "fixture-host");

            Assert.Equal(Sha256Hex("fixture-host"), key);
            Assert.NotEqual(Sha256Hex(string.Empty), key);
            Assert.NotEqual(Sha256Hex("HANDSTACK_HOSTACCESSID"), key);
        }

        [Fact]
        public void FailingMachineIdProviderFallsBackToHostName()
        {
            var key = HostAccessKey.Derive("", () => throw new UnauthorizedAccessException(), () => "fixture-host");

            Assert.Equal(Sha256Hex("fixture-host"), key);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("HANDSTACK_HOSTACCESSID")]
        [InlineData("fixture-installation-secret")]
        public void HardwareIdNeverEqualsTheHostAccessKey(string? configured)
        {
            var key = HostAccessKey.Derive(configured, () => "fixture-machine", Fail);
            var hardwareID = HostAccessKey.DeriveHardwareID(() => "fixture-machine", Fail);

            Assert.NotEqual(key, hardwareID);
            Assert.Equal(Sha256Hex("HANDSTACK_HARDWARE_ID:fixture-machine"), hardwareID);
        }

        [Fact]
        public void HardwareIdFallsBackToHostNameAndThenToARandomValue()
        {
            Assert.Equal(Sha256Hex("HANDSTACK_HARDWARE_ID:fixture-host"), HostAccessKey.DeriveHardwareID(() => "", () => "fixture-host"));
            Assert.NotEqual(HostAccessKey.DeriveHardwareID(() => null, () => null), HostAccessKey.DeriveHardwareID(() => null, () => null));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(" ")]
        [InlineData("HANDSTACK_HOSTACCESSID")]
        public void NoUsableIdentifierYieldsEmptyKeyInsteadOfAPublicConstant(string? hostName)
        {
            Assert.Equal(string.Empty, HostAccessKey.Derive("", () => null, () => hostName));
            Assert.Equal(string.Empty, HostAccessKey.Derive("", () => throw new InvalidOperationException(), () => throw new InvalidOperationException()));
        }

        [Fact]
        public void RandomKeysDifferAndAreNotPublicConstants()
        {
            var first = HostAccessKey.CreateRandom();
            var second = HostAccessKey.CreateRandom();

            Assert.Equal(64, first.Length);
            Assert.NotEqual(first, second);
            Assert.NotEqual(Sha256Hex("HANDSTACK_HOSTACCESSID"), first);
        }
    }
}
