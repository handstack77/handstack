using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace updater.Updates;

public static class PackageSignature
{
    public const string PublicKeyFileName = "update-public-key.pem";

    public static byte[] CreatePayload(string version, string sha256, long size)
    {
        return Encoding.UTF8.GetBytes(string.Join('\n', "handstack-update-package-v1", version, sha256.ToLowerInvariant(), size.ToString(CultureInfo.InvariantCulture)));
    }

    public static bool Verify(ECDsa publicKey, string version, string sha256, long size, string signature)
    {
        if (string.IsNullOrWhiteSpace(sha256) == true || string.IsNullOrWhiteSpace(signature) == true)
        {
            return false;
        }

        var buffer = new byte[signature.Length];
        return Convert.TryFromBase64String(signature, buffer, out var length) == true
            && publicKey.VerifyData(CreatePayload(version, sha256, size), buffer.AsSpan(0, length), HashAlgorithmName.SHA256) == true;
    }
}
