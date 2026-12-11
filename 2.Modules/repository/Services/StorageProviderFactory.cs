using System;

using HandStack.Web.Entity;

using repository.Entity;
using repository.Extensions;

namespace repository.Services
{
    public interface IStorageProviderFactory
    {
        IStorageProvider? Create(Repository repository, string customPath1, string customPath2, string customPath3, DateTime? policyTime = null);

        IStorageProvider? Create(Repository repository, RepositoryItems repositoryItem);
    }

    public class StorageProviderFactory : IStorageProviderFactory
    {
        public IStorageProvider? Create(Repository repository, string customPath1, string customPath2, string customPath3, DateTime? policyTime = null)
        {
            ArgumentNullException.ThrowIfNull(repository);

            return Create(repository, repositoryManager => repositoryManager.GetPhysicalPath(repository, customPath1, customPath2, customPath3, policyTime));
        }

        public IStorageProvider? Create(Repository repository, RepositoryItems repositoryItem)
        {
            ArgumentNullException.ThrowIfNull(repository);
            ArgumentNullException.ThrowIfNull(repositoryItem);

            return Create(repository, repositoryManager => repositoryManager.GetRepositoryItemPath(repository, repositoryItem));
        }

        private static IStorageProvider? Create(Repository repository, Func<RepositoryManager, string> resolveFileSystemPath)
        {
            switch (StorageTypes.Normalize(repository.StorageType))
            {
                case StorageTypes.AzureBlob:
                    return new AzureBlobStorageProvider(repository);
                case StorageTypes.AwsS3:
                    return new AwsS3StorageProvider(repository);
                case StorageTypes.GoogleCloudStorage:
                    return new GoogleCloudStorageProvider(repository);
                case StorageTypes.FileSystem:
                    var repositoryManager = new RepositoryManager();
                    repositoryManager.PersistenceDirectoryPath = resolveFileSystemPath(repositoryManager);
                    return new FileSystemStorageProvider(repository, repositoryManager);
            }

            return null;
        }
    }
}
