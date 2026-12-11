using System;

namespace repository.Services
{
    public static class StorageTypes
    {
        public const string FileSystem = "FileSystem";
        public const string AzureBlob = "AzureBlob";
        public const string AwsS3 = "AwsS3";
        public const string GoogleCloudStorage = "GoogleCloudStorage";

        public static string Normalize(string? storageType)
        {
            if (string.Equals(storageType, "AWS_S3", StringComparison.OrdinalIgnoreCase) == true)
            {
                return AwsS3;
            }

            return storageType ?? "";
        }
    }
}
