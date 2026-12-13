using System.Collections.Generic;

using agent.Options;
using agent.Security;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace Agent.Tests
{
    public class SecurityTests
    {
        private const string FixturePassword = "fixture-password";

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("short-key", false)]
        [InlineData("CHANGE-THIS-KEY", false)]
        [InlineData("CHANGE-THIS-BRIDGE-KEY", false)]
        [InlineData("fixture-management-key", true)]
        public void WeakKeysAreRejected(string? key, bool strong)
        {
            Assert.Equal(strong, ManagementKeyPolicy.IsStrong(key));
        }

        [Fact]
        public void PasswordHashVerifiesOnlyTheOriginalPassword()
        {
            var hash = PasswordHash.Create(FixturePassword);

            Assert.True(PasswordHash.Verify(hash, FixturePassword));
            Assert.False(PasswordHash.Verify(hash, FixturePassword + "x"));
            Assert.NotEqual(hash, PasswordHash.Create(FixturePassword));
        }

        [Theory]
        [InlineData("")]
        [InlineData("plain-text")]
        [InlineData("pbkdf2-sha256$0$AAAA$AAAA")]
        [InlineData("pbkdf2-sha256$600000$!!!!$AAAA")]
        public void MalformedPasswordHashIsRejected(string hash)
        {
            Assert.False(PasswordHash.Verify(hash, FixturePassword));
        }

        [Fact]
        public void LoginAcceptsHashedAndPlainTextAccounts()
        {
            var validator = CreateValidator(
                new UserCredentialOptions { EmailID = "hashed@example.com", PasswordHash = PasswordHash.Create(FixturePassword), Password = "ignored-password" },
                new UserCredentialOptions { EmailID = "plain@example.com", Password = FixturePassword });

            Assert.True(validator.TryValidate("hashed@example.com", FixturePassword, out _, out _));
            Assert.False(validator.TryValidate("hashed@example.com", "ignored-password", out _, out _));
            Assert.True(validator.TryValidate("plain@example.com", FixturePassword, out _, out _));
        }

        private static UserCredentialValidator CreateValidator(params UserCredentialOptions[] users)
        {
            var services = new ServiceCollection().AddOptions().Configure<List<UserCredentialOptions>>(options => options.AddRange(users)).BuildServiceProvider();
            return new UserCredentialValidator(services.GetRequiredService<IOptionsMonitor<List<UserCredentialOptions>>>());
        }
    }
}
