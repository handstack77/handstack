using deploy.Updates;

using Xunit;

namespace Deploy.Tests
{
    public class UpdateVersionComparerTests
    {
        [Theory]
        [InlineData("2026.12.2.10", "2026.12.2.9", 1)]
        [InlineData("2026.12.2.9", "2026.12.2.10", -1)]
        [InlineData("2026.12.2.1", "2026.12.2", 1)]
        [InlineData("2026.12.2", "2026.12.2.0", 0)]
        [InlineData("2026.12.10", "2026.12.9", 1)]
        [InlineData("2026.12", "2026.12.0", 0)]
        [InlineData("2027.1.0", "2026.12.31.5", 1)]
        public void VersionsWithTwoToFourPartsCompareNumerically(string left, string right, int expectedSign)
        {
            Assert.Equal(expectedSign, System.Math.Sign(UpdateVersionComparer.Compare(left, right)));
        }

        [Theory]
        [InlineData("deploy-2026.12.2.zip", "2026.12.2")]
        [InlineData("deploy-2026.12.2.1.zip", "2026.12.2.1")]
        [InlineData("handstack-2026.12.zip", "2026.12")]
        public void PackageFileNameVersionIsExtracted(string fileName, string expectedVersion)
        {
            Assert.True(UpdateVersionComparer.TryExtractVersionFromPackageFileName(fileName, out var version));
            Assert.Equal(expectedVersion, version);
        }

        [Theory]
        [InlineData("deploy.zip")]
        [InlineData("deploy-2026.zip")]
        [InlineData("deploy-2026.12.2.1.5.zip")]
        public void PackageFileNameWithoutValidVersionIsRejected(string fileName)
        {
            Assert.False(UpdateVersionComparer.TryExtractVersionFromPackageFileName(fileName, out _));
        }
    }
}
