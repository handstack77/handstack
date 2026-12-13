using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

using deploy.Options;
using deploy.Security;
using deploy.Services;
using deploy.Updates;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace Deploy.Tests
{
    public class SecurityTests
    {
        private const string FixtureKey = "fixture-management-key";

        [Theory]
        [InlineData("", null, false)]
        [InlineData("", FixtureKey, false)]
        [InlineData(FixtureKey, null, false)]
        [InlineData(FixtureKey, "fixture-management-kez", false)]
        [InlineData(FixtureKey, FixtureKey, true)]
        public void UploadRequiresAConfiguredAndMatchingKey(string configured, string? supplied, bool allowed)
        {
            var validator = new ManagementKeyValidator(new FixedOptionsMonitor(new DeployOptions { ManagementKey = configured }));
            var httpContext = new DefaultHttpContext();
            if (supplied != null)
            {
                httpContext.Request.Headers["X-Deploy-Key"] = supplied;
            }

            var context = new AuthorizationFilterContext(new ActionContext(httpContext, new RouteData(), new ActionDescriptor()), []);
            new ManagementKeyActionFilter(validator).OnAuthorization(context);

            Assert.Equal(allowed, context.Result == null);
        }

        [Theory]
        [InlineData("", true)]
        [InlineData(FixtureKey, true)]
        [InlineData("short-key", false)]
        [InlineData("CHANGE-THIS-KEY-CHANGE-THIS-KEY", false)]
        public void WeakManagementKeysAreNotAcceptable(string key, bool acceptable)
        {
            Assert.Equal(acceptable, ManagementKeyPolicy.IsAcceptable(key));
        }

        [Fact]
        public void ManifestPackagesAreSignedWithAGeneratedKey()
        {
            using var directory = new TestDirectory();
            var (repository, signer) = CreateServices(new DeployOptions { StorageRoot = directory.Path });
            var manifest = BuildManifest(repository);

            signer.Sign(manifest);

            using var publicKey = ECDsa.Create();
            publicKey.ImportFromPem(File.ReadAllText(signer.PublicKeyPath));
            var package = Assert.Single(manifest.Packages);
            var signature = Convert.FromBase64String(package.PackageSignature);
            Assert.True(publicKey.VerifyData(PackageSignature.CreatePayload(package.Version, package.PackageSha256, package.PackageSize), signature, HashAlgorithmName.SHA256));
            Assert.False(publicKey.VerifyData(PackageSignature.CreatePayload("9999.01.001", package.PackageSha256, package.PackageSize), signature, HashAlgorithmName.SHA256));
            Assert.NotEmpty(manifest.PackageSignature);
        }

        [Fact]
        public void MissingConfiguredKeyLeavesManifestUnsigned()
        {
            using var directory = new TestDirectory();
            var keyPath = System.IO.Path.Combine(directory.Path, "missing", "update-private-key.pem");
            var (repository, signer) = CreateServices(new DeployOptions { StorageRoot = directory.Path, SigningKeyPath = keyPath });
            var manifest = BuildManifest(repository);

            signer.Sign(manifest);

            Assert.Empty(manifest.PackageSignature);
            Assert.False(File.Exists(keyPath));
        }

        [Fact]
        public void ExistingKeyIsNotOverwritten()
        {
            using var directory = new TestDirectory();
            var (_, signer) = CreateServices(new DeployOptions { StorageRoot = directory.Path });
            Assert.True(signer.GenerateKeyPair());
            var original = File.ReadAllText(signer.PrivateKeyPath);

            Assert.False(signer.GenerateKeyPair());
            Assert.Equal(original, File.ReadAllText(signer.PrivateKeyPath));
        }

        [Fact]
        public void PrivateKeyIsNeverCreatedUnderThePublicRoot()
        {
            using var directory = new TestDirectory();
            var (_, signer) = CreateServices(new DeployOptions { StorageRoot = directory.Path, PublicRootPath = directory.Path });

            Assert.False(signer.GenerateKeyPair());
            Assert.False(File.Exists(signer.PrivateKeyPath));
        }

        private static (UpdatePackageRepositoryService Repository, PackageSigningService Signer) CreateServices(DeployOptions options)
        {
            var monitor = new FixedOptionsMonitor(options);
            var repository = new UpdatePackageRepositoryService(monitor, NullLogger<UpdatePackageRepositoryService>.Instance);
            return (repository, new PackageSigningService(monitor, repository, NullLogger<PackageSigningService>.Instance));
        }

        private static UpdateManifestDocument BuildManifest(UpdatePackageRepositoryService repository)
        {
            var content = Encoding.UTF8.GetBytes("package");
            var file = new FormFile(new MemoryStream(content), 0, content.Length, "file", "deploy-2026.05.001.zip");
            repository.SavePackage(file, null, null);
            return repository.BuildManifest("http://localhost:8520/release");
        }

        private sealed class FixedOptionsMonitor(DeployOptions options) : IOptionsMonitor<DeployOptions>
        {
            public DeployOptions CurrentValue => options;

            public DeployOptions Get(string? name) => options;

            public IDisposable? OnChange(Action<DeployOptions, string?> listener) => null;
        }

        private sealed class TestDirectory : IDisposable
        {
            public TestDirectory()
            {
                Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "handstack-deploy-security-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path);
            }

            public string Path { get; }

            public void Dispose() => Directory.Delete(Path, true);
        }
    }
}
