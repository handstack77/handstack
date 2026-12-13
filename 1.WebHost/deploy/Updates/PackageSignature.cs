using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace deploy.Updates;

public static class PackageSignature
{
    public const string PrivateKeyFileName = "update-private-key.pem";
    public const string PublicKeyFileName = "update-public-key.pem";

    public static byte[] CreatePayload(string version, string sha256, long size)
    {
        return Encoding.UTF8.GetBytes(string.Join('\n', "handstack-update-package-v1", version, sha256.ToLowerInvariant(), size.ToString(CultureInfo.InvariantCulture)));
    }

    public static string Create(ECDsa privateKey, string version, string sha256, long size)
    {
        return System.Convert.ToBase64String(privateKey.SignData(CreatePayload(version, sha256, size), HashAlgorithmName.SHA256));
    }
}
