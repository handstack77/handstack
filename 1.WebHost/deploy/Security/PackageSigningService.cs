using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

using deploy.Options;
using deploy.Services;
using deploy.Updates;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace deploy.Security
{
    public sealed class PackageSigningService
    {
        private readonly IOptionsMonitor<DeployOptions> optionsMonitor;
        private readonly IUpdatePackageRepositoryService repositoryService;
        private readonly ILogger<PackageSigningService> logger;
        private readonly Lazy<string?> privateKeyPem;

        public PackageSigningService(IOptionsMonitor<DeployOptions> optionsMonitor, IUpdatePackageRepositoryService repositoryService, ILogger<PackageSigningService> logger)
        {
            this.optionsMonitor = optionsMonitor;
            this.repositoryService = repositoryService;
            this.logger = logger;
            privateKeyPem = new Lazy<string?>(LoadPrivateKey);
        }

        private bool UsesDefaultKeyPath => string.IsNullOrWhiteSpace(optionsMonitor.CurrentValue.SigningKeyPath) == true;

        public string PrivateKeyPath
        {
            get
            {
                if (UsesDefaultKeyPath == true)
                {
                    return Path.Combine(repositoryService.StorageRootPath, "keys", PackageSignature.PrivateKeyFileName);
                }

                return Path.GetFullPath(optionsMonitor.CurrentValue.SigningKeyPath.Trim(), Path.GetFullPath(AppContext.BaseDirectory));
            }
        }

        public string PublicKeyPath => Path.Combine(Path.GetDirectoryName(PrivateKeyPath)!, PackageSignature.PublicKeyFileName);

        public bool Initialize()
        {
            return privateKeyPem.Value != null;
        }

        public void Sign(UpdateManifestDocument manifest)
        {
            ArgumentNullException.ThrowIfNull(manifest);

            var pem = privateKeyPem.Value;
            if (pem == null)
            {
                return;
            }

            using var privateKey = ECDsa.Create();
            privateKey.ImportFromPem(pem);
            manifest.PackageSignature = PackageSignature.Create(privateKey, manifest.Version, manifest.PackageSha256, manifest.PackageSize);
            foreach (var package in manifest.Packages)
            {
                package.PackageSignature = PackageSignature.Create(privateKey, package.Version, package.PackageSha256, package.PackageSize);
            }
        }

        public bool GenerateKeyPair()
        {
            var privateKeyPath = PrivateKeyPath;
            var publicKeyPath = PublicKeyPath;
            if (IsUnderPublicRoot(privateKeyPath) == true)
            {
                logger.LogError("서명 개인 키는 공개 정적 파일 경로 아래에 둘 수 없습니다. PrivateKeyPath={PrivateKeyPath}", privateKeyPath);
                return false;
            }

            if (File.Exists(privateKeyPath) == true || File.Exists(publicKeyPath) == true)
            {
                logger.LogError("서명 키 파일이 이미 있어 덮어쓰지 않습니다. PrivateKeyPath={PrivateKeyPath}, PublicKeyPath={PublicKeyPath}", privateKeyPath, publicKeyPath);
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(privateKeyPath)!);
            using var privateKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            WriteNewFile(privateKeyPath, privateKey.ExportPkcs8PrivateKeyPem(), ownerOnly: true);
            WriteNewFile(publicKeyPath, privateKey.ExportSubjectPublicKeyInfoPem(), ownerOnly: false);
            logger.LogInformation("서명 키를 만들었습니다. PrivateKeyPath={PrivateKeyPath}, PublicKeyPath={PublicKeyPath}", privateKeyPath, publicKeyPath);
            return true;
        }

        private string? LoadPrivateKey()
        {
            try
            {
                var privateKeyPath = PrivateKeyPath;
                if (IsUnderPublicRoot(privateKeyPath) == true)
                {
                    logger.LogWarning("서명 개인 키가 공개 정적 파일 경로 아래에 있어 사용하지 않습니다. manifest를 서명 없이 제공합니다. PrivateKeyPath={PrivateKeyPath}", privateKeyPath);
                    return null;
                }

                if (File.Exists(privateKeyPath) == false)
                {
                    if (UsesDefaultKeyPath == false || GenerateKeyPair() == false)
                    {
                        logger.LogWarning("서명 개인 키가 없어 manifest를 서명 없이 제공합니다. updater는 이 manifest의 업데이트를 거부합니다. PrivateKeyPath={PrivateKeyPath}", privateKeyPath);
                        return null;
                    }
                }

                var pem = File.ReadAllText(privateKeyPath);
                using var privateKey = ECDsa.Create();
                privateKey.ImportFromPem(pem);
                privateKey.SignData([0], HashAlgorithmName.SHA256);

                var publicKeyPath = PublicKeyPath;
                if (File.Exists(publicKeyPath) == false)
                {
                    WriteNewFile(publicKeyPath, privateKey.ExportSubjectPublicKeyInfoPem(), ownerOnly: false);
                }

                logger.LogInformation("manifest 패키지 서명을 사용합니다. updater 폴더에 복사할 공개 키: {PublicKeyPath}", publicKeyPath);
                return pem;
            }
            catch (Exception exception) when (exception is CryptographicException or ArgumentException or IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "서명 키를 준비하지 못해 manifest를 서명 없이 제공합니다. updater는 이 manifest의 업데이트를 거부합니다.");
                return null;
            }
        }

        private bool IsUnderPublicRoot(string path)
        {
            var publicRootPath = Path.GetFullPath(repositoryService.PublicRootPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() == true ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return Path.GetFullPath(path).StartsWith(publicRootPath, comparison);
        }

        private static void WriteNewFile(string path, string content, bool ownerOnly)
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows() && ownerOnly == true)
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using var writer = new StreamWriter(path, new UTF8Encoding(false), options);
            writer.Write(content);
        }
    }
}
