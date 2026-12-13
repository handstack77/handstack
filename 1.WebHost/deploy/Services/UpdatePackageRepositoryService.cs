using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

using deploy.Entity;
using deploy.Options;

using deploy.Updates;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace deploy.Services
{
    public sealed class UpdatePackageRepositoryService(
        IOptionsMonitor<DeployOptions> optionsMonitor,
        ILogger<UpdatePackageRepositoryService> logger) : IUpdatePackageRepositoryService
    {
        private readonly object syncRoot = new();
        private readonly IOptionsMonitor<DeployOptions> optionsMonitor = optionsMonitor;
        private readonly string executableBasePath = Path.GetFullPath(AppContext.BaseDirectory);
        private readonly ILogger<UpdatePackageRepositoryService> logger = logger;
        private bool isStorageFallbackLogged;

        private DeployOptions CurrentOptions => optionsMonitor.CurrentValue;

        public string StorageRootPath
        {
            get
            {
                var storageRoot = ResolveStorageRoot();
                Directory.CreateDirectory(storageRoot);
                return storageRoot;
            }
        }

        public string PublicRootPath
        {
            get
            {
                var configuredPath = CurrentOptions.PublicRootPath;
                var path = string.IsNullOrWhiteSpace(configuredPath) == true
                    ? Path.Combine(StorageRootPath, "public")
                    : ResolvePath(configuredPath, executableBasePath);

                Directory.CreateDirectory(path);
                return path;
            }
        }

        private string PackagesRootPath
        {
            get
            {
                var path = Path.Combine(PublicRootPath, "packages");
                Directory.CreateDirectory(path);
                return path;
            }
        }

        private string ErrorsRootPath
        {
            get
            {
                var path = Path.Combine(StorageRootPath, "errors");
                Directory.CreateDirectory(path);
                return path;
            }
        }

        private string CatalogFilePath => Path.Combine(StorageRootPath, "update-catalog.json");

        public string PublicRequestPath => string.IsNullOrWhiteSpace(CurrentOptions.PublicRequestPath) == true
            ? "release"
            : CurrentOptions.PublicRequestPath.Trim('/');

        public IReadOnlyList<UpdateCatalogPackage> GetPackages()
        {
            lock (syncRoot)
            {
                return LoadCatalog()
                    .Packages
                    .Where(item => File.Exists(Path.Combine(PackagesRootPath, item.FileName)) == true)
                    .OrderByDescending(item => item.Version, Comparer<string>.Create(UpdateVersionComparer.Compare))
                    .ToList();
            }
        }

        public UpdateCatalogPackage SavePackage(IFormFile file, string? releaseNotes, DateTimeOffset? releaseDate)
        {
            lock (syncRoot)
            {
                if (file == null || file.Length <= 0)
                {
                    throw new InvalidOperationException("업로드 파일 확인 필요.");
                }

                var safeFileName = SanitizeFileName(Path.GetFileName(file.FileName));
                if (UpdateVersionComparer.TryExtractVersionFromPackageFileName(safeFileName, out var version) == false)
                {
                    throw new InvalidOperationException("배포 패키지 파일명에서 버전을 확인할 수 없습니다. 예: deploy-2026.04.001.zip");
                }

                var packagesRootPath = PackagesRootPath;
                var destinationFilePath = Path.Combine(packagesRootPath, safeFileName);
                var temporaryFilePath = $"{destinationFilePath}.{Guid.NewGuid():N}.tmp";
                string sha256;
                long size;
                try
                {
                    using (var stream = new FileStream(temporaryFilePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    {
                        file.CopyTo(stream);
                        stream.Flush(true);
                        size = stream.Length;
                        stream.Position = 0;
                        sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                    }

                    File.Move(temporaryFilePath, destinationFilePath, true);
                }
                catch
                {
                    if (File.Exists(temporaryFilePath) == true)
                    {
                        File.Delete(temporaryFilePath);
                    }

                    throw;
                }

                var package = new UpdateCatalogPackage
                {
                    Version = version,
                    FileName = safeFileName,
                    Sha256 = sha256,
                    Size = size,
                    ReleaseDate = releaseDate ?? DateTimeOffset.UtcNow,
                    ReleaseNotes = releaseNotes?.Trim() ?? "",
                    UploadedAt = DateTimeOffset.UtcNow
                };

                var catalog = LoadCatalog();
                var replacedPackages = catalog.Packages
                    .Where(item => UpdateVersionComparer.Compare(item.Version, version) == 0)
                    .ToList();
                catalog.Packages.RemoveAll(item => UpdateVersionComparer.Compare(item.Version, version) == 0);
                catalog.Packages.Add(package);
                catalog.Packages = catalog.Packages
                    .OrderBy(item => item.Version, Comparer<string>.Create(UpdateVersionComparer.Compare))
                    .ToList();

                var json = JsonSerializer.Serialize(catalog, UpdateJson.DefaultSerializerOptions);
                WriteAllTextAtomic(CatalogFilePath, json + Environment.NewLine);

                foreach (var replacedPackage in replacedPackages)
                {
                    DeleteReplacedPackageFile(packagesRootPath, replacedPackage.FileName, destinationFilePath);
                }

                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation(
                        "Update package saved. Version={Version}, FileName={FileName}, Size={Size}, Sha256={Sha256}",
                        package.Version,
                        package.FileName,
                        package.Size,
                        package.Sha256);
                }

                return package;
            }
        }

        public UpdateManifestDocument BuildManifest(string publicBaseUri)
        {
            lock (syncRoot)
            {
                var packages = LoadCatalog()
                    .Packages
                    .Where(item => File.Exists(Path.Combine(PackagesRootPath, item.FileName)) == true)
                    .OrderBy(item => item.Version, Comparer<string>.Create(UpdateVersionComparer.Compare))
                    .ToList();
                if (packages.Count == 0)
                {
                    throw new FileNotFoundException("공개된 배포 패키지가 없습니다.", PackagesRootPath);
                }

                var latestPackage = packages[^1];
                ArgumentNullException.ThrowIfNull(publicBaseUri);
                return new UpdateManifestDocument
                {
                    Version = latestPackage.Version,
                    ReleaseDate = latestPackage.ReleaseDate,
                    PackageUri = BuildPackageUri(publicBaseUri, latestPackage.FileName),
                    PackageSha256 = latestPackage.Sha256,
                    PackageSize = latestPackage.Size,
                    Mandatory = CurrentOptions.Mandatory,
                    MaintenanceMode = CurrentOptions.MaintenanceMode,
                    ReleaseNotes = string.IsNullOrWhiteSpace(CurrentOptions.ReleaseNotes) == false
                        ? CurrentOptions.ReleaseNotes.Trim()
                        : latestPackage.ReleaseNotes,
                    Packages = packages.Select(item => new UpdatePackageDescriptor
                    {
                        Version = item.Version,
                        ReleaseDate = item.ReleaseDate,
                        PackageUri = BuildPackageUri(publicBaseUri, item.FileName),
                        PackageSha256 = item.Sha256,
                        PackageSize = item.Size,
                        ReleaseNotes = item.ReleaseNotes
                    }).ToList()
                };
            }
        }

        public OperationResult SaveDeployError(string message, string? source, string? version, IFormFile? file)
        {
            lock (syncRoot)
            {
                if (string.IsNullOrWhiteSpace(message) == true)
                {
                    return new OperationResult
                    {
                        Success = false,
                        ErrorCode = "invalid_payload",
                        Message = "message 확인 필요."
                    };
                }

                var bucketDirectoryPath = Path.Combine(ErrorsRootPath, DateTimeOffset.UtcNow.ToString("yyyyMMdd"));
                Directory.CreateDirectory(bucketDirectoryPath);

                var safeVersion = string.IsNullOrWhiteSpace(version) == true ? "unknown" : SanitizeFileName(version);
                var safeSource = string.IsNullOrWhiteSpace(source) == true ? "unknown" : SanitizeFileName(source);
                var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
                var baseFileName = $"{timestamp}-{safeSource}-{safeVersion}";

                var textFilePath = Path.Combine(bucketDirectoryPath, $"{baseFileName}.txt");
                File.WriteAllText(
                    textFilePath,
                    string.Join(
                        Environment.NewLine,
                        new[]
                        {
                            $"reportedAt={DateTimeOffset.UtcNow:O}",
                            $"source={source}",
                            $"version={version}",
                            "",
                            message.Trim()
                        }));

                if (file != null && file.Length > 0)
                {
                    var attachmentPath = Path.Combine(bucketDirectoryPath, $"{baseFileName}-{SanitizeFileName(Path.GetFileName(file.FileName))}");
                    using var stream = new FileStream(attachmentPath, FileMode.Create, FileAccess.Write, FileShare.None);
                    file.CopyTo(stream);
                }

                logger.LogWarning(
                    "Deploy error reported. Source={Source}, Version={Version}, MessageLength={MessageLength}",
                    source,
                    version,
                    message.Length);

                return new OperationResult
                {
                    Success = true,
                    Message = "오류 로그가 저장되었습니다."
                };
            }
        }

        private UpdateCatalogDocument LoadCatalog()
        {
            if (File.Exists(CatalogFilePath) == false)
            {
                return new UpdateCatalogDocument();
            }

            var json = File.ReadAllText(CatalogFilePath);
            return JsonSerializer.Deserialize<UpdateCatalogDocument>(json, UpdateJson.DefaultSerializerOptions)
                ?? new UpdateCatalogDocument();
        }

        private string ResolveStorageRoot()
        {
            if (string.IsNullOrWhiteSpace(CurrentOptions.StorageRoot) == false)
            {
                return ResolvePath(CurrentOptions.StorageRoot.Trim(), executableBasePath);
            }

            var handstackHome = Environment.GetEnvironmentVariable("HANDSTACK_HOME");
            if (string.IsNullOrWhiteSpace(handstackHome) == false)
            {
                return Path.GetFullPath(Path.Combine(handstackHome.Trim(), "deploy"));
            }

            var fallbackPath = Path.Combine(executableBasePath, "storage");
            if (isStorageFallbackLogged == false)
            {
                isStorageFallbackLogged = true;
                logger.LogWarning(
                    "Deploy:StorageRoot와 HANDSTACK_HOME이 모두 비어 실행 디렉터리 하위 저장소를 사용합니다. 재빌드나 컨테이너 재생성 때 패키지와 서명 키가 사라질 수 있습니다. StoragePath={StoragePath}",
                    fallbackPath);
            }

            return fallbackPath;
        }

        private static void WriteAllTextAtomic(string path, string content)
        {
            var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temporaryPath, content);
                File.Move(temporaryPath, path, true);
            }
            catch
            {
                if (File.Exists(temporaryPath) == true)
                {
                    File.Delete(temporaryPath);
                }

                throw;
            }
        }

        private void DeleteReplacedPackageFile(string packagesRootPath, string replacedFileName, string currentFilePath)
        {
            if (string.IsNullOrWhiteSpace(replacedFileName) == true)
            {
                return;
            }

            var comparison = OperatingSystem.IsWindows() == true ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var replacedFilePath = Path.GetFullPath(Path.Combine(packagesRootPath, replacedFileName));
            var rootFullPath = Path.GetFullPath(packagesRootPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (replacedFilePath.StartsWith(rootFullPath, comparison) == false
                || string.Equals(replacedFilePath, Path.GetFullPath(currentFilePath), comparison) == true
                || File.Exists(replacedFilePath) == false)
            {
                return;
            }

            try
            {
                File.Delete(replacedFilePath);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Replaced update package file delete failed. FileName={FileName}", replacedFileName);
            }
        }

        private static string BuildPackageUri(string publicBaseUri, string fileName)
        {
            return $"{publicBaseUri.TrimEnd('/')}/packages/{Uri.EscapeDataString(fileName)}";
        }

        private static string ResolvePath(string path, string basePath)
        {
            return Path.IsPathRooted(path) == true
                ? path
                : Path.GetFullPath(Path.Combine(basePath, path));
        }

        private static string SanitizeFileName(string value)
        {
            var invalidFileNameChars = Path.GetInvalidFileNameChars();
            var buffer = value.Select(ch => invalidFileNameChars.Contains(ch) ? '_' : ch).ToArray();
            return new string(buffer);
        }
    }
}
