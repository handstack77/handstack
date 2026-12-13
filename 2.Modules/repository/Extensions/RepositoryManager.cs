using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Specialized;
using Azure.Storage.Sas;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.Entity;

using Serilog;

namespace repository.Extensions
{
    public class RepositoryManager
    {
        private ILogger logger { get; }
        private readonly string directoryPathFlag = "/";
        private string persistenceDirectoryPath = "";

        public string PersistenceDirectoryPath
        {
            get { return this.persistenceDirectoryPath; }
            set { this.persistenceDirectoryPath = value; }
        }

        public RepositoryManager()
        {
            this.logger = Log.Logger;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) == true)
            {
                directoryPathFlag = @"\";
            }
            else
            {
                directoryPathFlag = "/";
            }
        }

        public RepositoryManager(ILogger logger) : base()
        {
            this.logger = logger;
        }

        public string GetPolicyPath(Repository repository, DateTime? policyTime = null)
        {
            ArgumentNullException.ThrowIfNull(repository);
            if (repository.IsAutoPath == false)
            {
                return "";
            }

            var time = policyTime.GetValueOrDefault(DateTime.Now);
            return repository.PolicyPathID switch
            {
                "1" => time.ToString("yyyy"),
                "2" => time.ToString("yyyy-MM"),
                "3" => time.ToString("yyyy-MM-dd"),
                _ => "",
            };
        }

        public static string NormalizePolicyPath(string? policyPath)
        {
            var result = policyPath.ToStringSafe().Trim().Trim('/', '\\');
            if (result.Length > 0 && result.All(char.IsAsciiDigit) == true)
            {
                if (result.Length == 6)
                {
                    result = result[..4] + "-" + result.Substring(4, 2);
                }
                else if (result.Length == 8)
                {
                    result = result[..4] + "-" + result.Substring(4, 2) + "-" + result.Substring(6, 2);
                }
            }

            return result;
        }

        private string GetPolicyDirectory(string policyPath)
        {
            return string.IsNullOrEmpty(policyPath) == true ? "" : policyPath + directoryPathFlag;
        }

        public string GetPhysicalPath(Repository repository, string customPath1, string customPath2, string customPath3, DateTime? policyTime = null)
        {
            string? result;
            ArgumentNullException.ThrowIfNull(repository);
            if (repository.IsAutoPath == true)
            {
                var dynamicPath = GetCustomFileStoragePath(customPath1, customPath2, customPath3) + GetPolicyDirectory(GetPolicyPath(repository, policyTime));
                result = PathExtensions.Combine(repository.PhysicalPath, dynamicPath);
            }
            else
            {
                result = PathExtensions.Combine(repository.PhysicalPath, GetCustomFileStoragePath(customPath1, customPath2, customPath3));
            }

            result = new DirectoryInfo(result).FullName.Replace("\\", "/");
            return result;
        }

        public string GetRelativePath(Repository repository, string customPath1, string customPath2, string customPath3, DateTime? policyTime = null)
        {
            string result;
            ArgumentNullException.ThrowIfNull(repository);
            if (repository.IsAutoPath == true)
            {
                result = GetCustomFileStoragePath(customPath1, customPath2, customPath3) + GetPolicyDirectory(GetPolicyPath(repository, policyTime));
            }
            else
            {
                result = GetCustomFileStoragePath(customPath1, customPath2, customPath3);
            }

            return result;
        }

        public string GetRelativePath(Repository repository, RepositoryItems repositoryItem)
        {
            ArgumentNullException.ThrowIfNull(repository);
            ArgumentNullException.ThrowIfNull(repositoryItem);

            var result = GetCustomFileStoragePath(repositoryItem.CustomPath1, repositoryItem.CustomPath2, repositoryItem.CustomPath3);
            if (repository.IsAutoPath == true)
            {
                result += GetPolicyDirectory(NormalizePolicyPath(repositoryItem.PolicyPath));
            }

            return result;
        }

        public string GetRepositoryItemPath(Repository repository, RepositoryItems repositoryItem)
        {
            ArgumentNullException.ThrowIfNull(repositoryItem);

            string? result;
            ArgumentNullException.ThrowIfNull(repository);
            if (repository.StorageType == "AzureBlob")
            {
                if (repository.IsAutoPath == true)
                {
                    var policyPath = NormalizePolicyPath(repositoryItem.PolicyPath);
                    result = GetCustomUrlPath(repositoryItem.CustomPath1, repositoryItem.CustomPath2, repositoryItem.CustomPath3) + (string.IsNullOrEmpty(policyPath) == true ? "" : policyPath + "/");
                }
                else
                {
                    result = GetCustomUrlPath(repositoryItem.CustomPath1, repositoryItem.CustomPath2, repositoryItem.CustomPath3);
                }
            }
            else
            {
                if (repository.IsAutoPath == true)
                {
                    var dynamicPath = GetRelativePath(repository, repositoryItem);
                    result = PathExtensions.Combine(repository.PhysicalPath, dynamicPath);
                }
                else
                {
                    result = PathExtensions.Combine(repository.PhysicalPath, GetCustomFileStoragePath(repositoryItem.CustomPath1, repositoryItem.CustomPath2, repositoryItem.CustomPath3));
                }
            }

            return result;
        }

        private Uri? GetServiceSasUriForContainer(BlobContainerClient blobContainerClient, string? storedPolicyName = null)
        {
            return GetServiceSasUriForContainer(blobContainerClient, DateTime.Now.AddHours(1), storedPolicyName);
        }

        private Uri? GetServiceSasUriForContainer(BlobContainerClient blobContainerClient, DateTime expiresOn, string? storedPolicyName = null)
        {
            if (blobContainerClient.CanGenerateSasUri)
            {
                var sasBuilder = new BlobSasBuilder()
                {
                    BlobContainerName = blobContainerClient.Name,
                    Resource = "c"
                };

                if (storedPolicyName == null)
                {
                    sasBuilder.ExpiresOn = expiresOn;
                    sasBuilder.SetPermissions(BlobSasPermissions.Read);
                }
                else
                {
                    sasBuilder.Identifier = storedPolicyName;
                }

                var sasUri = blobContainerClient.GenerateSasUri(sasBuilder);
                return sasUri;
            }
            else
            {
                logger.Warning("[{LogCategory}] 서비스 SAS를 생성하려면 BlobContainerClient 공유 키 자격 증명이 있어야합니다", "RepositoryManager/GetServiceSasUriForContainer");
                return null;
            }
        }

        private Uri? GetServiceSasUriForBlob(BlobClient blobClient, string? storedPolicyName = null)
        {
            return GetServiceSasUriForBlob(blobClient, DateTimeOffset.UtcNow.AddHours(1), storedPolicyName);
        }

        private Uri? GetServiceSasUriForBlob(BlobClient blobClient, DateTimeOffset expiresOn, string? storedPolicyName = null)
        {
            if (blobClient.CanGenerateSasUri)
            {
                var sasBuilder = new BlobSasBuilder()
                {
                    BlobContainerName = blobClient.GetParentBlobContainerClient().Name,
                    BlobName = blobClient.Name,
                    Resource = "b"
                };

                if (storedPolicyName == null)
                {
                    sasBuilder.ExpiresOn = expiresOn;
                    sasBuilder.SetPermissions(BlobSasPermissions.Read);
                }
                else
                {
                    sasBuilder.Identifier = storedPolicyName;
                }

                var sasUri = blobClient.GenerateSasUri(sasBuilder);
                return sasUri;
            }
            else
            {
                logger.Warning("[{LogCategory}] 서비스 SAS를 생성하려면 BlobClient에 공유 키 자격 증명이 있어야합니다", "RepositoryManager/GetServiceSasUriForBlob");
                return null;
            }
        }

        public string GetCustomUrlPath(string customPath1, string customPath2, string customPath3)
        {
            var result = "";
            if (!string.IsNullOrWhiteSpace(customPath1))
            {
                result += customPath1 + "/";
            }

            if (!string.IsNullOrWhiteSpace(customPath2))
            {
                result += customPath2 + "/";
            }

            if (!string.IsNullOrWhiteSpace(customPath3))
            {
                result += customPath3 + "/";
            }

            return result;
        }

        public string GetCustomFileStoragePath(string customPath1, string customPath2, string customPath3)
        {
            var result = "";
            if (!string.IsNullOrWhiteSpace(customPath1))
            {
                result += customPath1 + directoryPathFlag;
            }

            if (!string.IsNullOrWhiteSpace(customPath2))
            {
                result += customPath2 + directoryPathFlag;
            }

            if (!string.IsNullOrWhiteSpace(customPath3))
            {
                result += customPath3 + directoryPathFlag;
            }

            return result;
        }

        public void WriteTextFile(string fileName, string addedText)
        {
            File.WriteAllText(PathExtensions.Combine(persistenceDirectoryPath, fileName), addedText);
        }

        public string GetDuplicateCheckUniqueFileName(string fileName)
        {
            string result;
            if (File.Exists(PathExtensions.Combine(this.PersistenceDirectoryPath, fileName)) == true)
            {
                var originalFileName = fileName;
                var i = 0;
                var extension = Path.GetExtension(fileName);

                if (!string.IsNullOrWhiteSpace(extension))
                {
                    ArgumentNullException.ThrowIfNull(fileName);

                    _ = fileName.Replace(extension, "");
                }

                FileInfo fileInfo;
                do
                {
                    fileName = string.Concat(originalFileName, " (", (i++).ToString(), ")", extension);
                    fileInfo = new FileInfo(PathExtensions.Combine(this.PersistenceDirectoryPath, fileName));
                } while (fileInfo.Exists);

                result = fileName;
            }
            else
            {
                result = fileName;
            }

            return result;
        }

        public bool IsStorageFilePath(string fileName)
        {
            return StoragePathGuard.IsFileUnderDirectory(this.PersistenceDirectoryPath, fileName);
        }

        public string GetSavePath(string itemID)
        {
            if (IsStorageFilePath(itemID) == false)
            {
                logger.Warning("[{LogCategory}] 저장 폴더 밖 파일 경로 차단: {FileName}", "RepositoryManager/GetSavePath", itemID);
                throw new InvalidOperationException("저장 폴더를 벗어나는 파일 경로 확인 필요");
            }

            var saveFolder = new DirectoryInfo(this.PersistenceDirectoryPath);

            if (saveFolder.Exists == false)
            {
                saveFolder.Create();
            }

            return PathExtensions.Combine(this.PersistenceDirectoryPath, itemID);
        }

        public void Move(string sourceFileName, string destnationFileName)
        {
            if (!string.IsNullOrWhiteSpace(sourceFileName))
            {
                var fileName = GetSavePath(sourceFileName);
                if (File.Exists(fileName) == true)
                {
                    File.Move(fileName, destnationFileName, true);
                }
            }
        }

        public void Delete(string itemID)
        {
            if (!string.IsNullOrWhiteSpace(itemID))
            {
                if (IsStorageFilePath(itemID) == false)
                {
                    logger.Warning("[{LogCategory}] 저장 폴더 밖 파일 삭제 차단: {FileName}", "RepositoryManager/Delete", itemID);
                    return;
                }

                var fileName = PathExtensions.Combine(this.PersistenceDirectoryPath, itemID);
                if (File.Exists(fileName) == true)
                {
                    File.Delete(fileName);
                }
            }
        }

        private static void getThumbnailSize(int originalWidth, int originalHeight, bool keepOriginalSizeRatio, int thumbnailMaxWidth, int thumbnailMaxHeight, out int thumbnailWidth, out int thumbnailHeight)
        {
            if (keepOriginalSizeRatio)
            {
                thumbnailWidth = originalWidth;
                thumbnailHeight = originalHeight;
                var ratio = (originalHeight / ((Single)originalWidth)) * 100f;
                if (ratio < 100f)
                {
                    if (originalWidth > thumbnailMaxWidth)
                    {
                        thumbnailWidth = thumbnailMaxWidth;
                        thumbnailHeight = (originalHeight * thumbnailMaxWidth) / originalWidth;
                    }
                }
                else if (originalHeight > thumbnailMaxHeight)
                {
                    thumbnailWidth = (originalWidth * thumbnailMaxHeight) / originalHeight;
                    thumbnailHeight = thumbnailMaxHeight;
                }
            }
            else
            {
                thumbnailWidth = thumbnailMaxWidth;
                thumbnailHeight = thumbnailMaxHeight;
            }
        }
    }
}

