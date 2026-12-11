using System;
using System.IO;
using System.Linq;
using System.Text;

using deploy.Options;
using deploy.Services;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace Deploy.Tests
{
    [Collection("HandstackHomeEnvironment")]
    public class RepositoryServiceTests
    {
        [Fact]
        public void SameNumericVersionReplacesCatalogEntryAndRemovesOldFile()
        {
            using var directory = new TestDirectory();
            var service = CreateService(directory.Path);

            var first = service.SavePackage(CreateFile("deploy-2026.04.001.zip", "first"), "notes", null);
            var second = service.SavePackage(CreateFile("deploy-2026.04.1.zip", "second-content"), "notes", null);

            var packages = service.GetPackages();
            var package = Assert.Single(packages);
            Assert.Equal("deploy-2026.04.1.zip", package.FileName);
            Assert.Equal(second.Sha256, package.Sha256);
            Assert.NotEqual(first.Sha256, package.Sha256);

            var packagesDirectory = Path.Combine(service.PublicRootPath, "packages");
            Assert.False(File.Exists(Path.Combine(packagesDirectory, "deploy-2026.04.001.zip")));
            Assert.Equal("second-content", File.ReadAllText(Path.Combine(packagesDirectory, "deploy-2026.04.1.zip")));
        }

        [Fact]
        public void ReuploadOfSameFileNameReplacesContentWithoutLeavingTemporaryFiles()
        {
            using var directory = new TestDirectory();
            var service = CreateService(directory.Path);

            service.SavePackage(CreateFile("deploy-2026.05.001.zip", "old"), null, null);
            var replaced = service.SavePackage(CreateFile("deploy-2026.05.001.zip", "new-content"), null, null);

            var packagesDirectory = Path.Combine(service.PublicRootPath, "packages");
            Assert.Equal("new-content", File.ReadAllText(Path.Combine(packagesDirectory, "deploy-2026.05.001.zip")));
            Assert.Equal("new-content".Length, replaced.Size);
            Assert.Empty(Directory.GetFiles(packagesDirectory, "*.tmp"));
            Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp", SearchOption.AllDirectories));
            Assert.Single(service.GetPackages());
        }

        [Fact]
        public void BlankStorageRootUsesHandstackHomeDeployDirectory()
        {
            using var directory = new TestDirectory();
            var previous = Environment.GetEnvironmentVariable("HANDSTACK_HOME");
            Environment.SetEnvironmentVariable("HANDSTACK_HOME", directory.Path);
            try
            {
                var service = CreateService("");
                Assert.Equal(Path.Combine(directory.Path, "deploy", "public"), service.PublicRootPath);
            }
            finally
            {
                Environment.SetEnvironmentVariable("HANDSTACK_HOME", previous);
            }
        }

        private static UpdatePackageRepositoryService CreateService(string storageRoot)
        {
            var options = new DeployOptions { StorageRoot = storageRoot };
            return new UpdatePackageRepositoryService(new FixedOptionsMonitor(options), NullLogger<UpdatePackageRepositoryService>.Instance);
        }

        private static FormFile CreateFile(string fileName, string content)
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", fileName);
        }

        private sealed class FixedOptionsMonitor(DeployOptions options) : IOptionsMonitor<DeployOptions>
        {
            public DeployOptions CurrentValue { get; } = options;

            public DeployOptions Get(string? name)
            {
                return CurrentValue;
            }

            public IDisposable? OnChange(Action<DeployOptions, string?> listener)
            {
                return null;
            }
        }

        private sealed class TestDirectory : IDisposable
        {
            private static readonly string Root = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "handstack-unit-tests"));

            public string Path { get; } = System.IO.Path.Combine(Root, Guid.NewGuid().ToString("N"));

            public TestDirectory()
            {
                Directory.CreateDirectory(Path);
            }

            public void Dispose()
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, true);
                }
            }
        }
    }
}
