using System;
using System.Security.Cryptography;
using System.Text;

namespace rdy.Security
{
    public static class HostAccessKey
    {
        public const string PlaceholderValue = "HANDSTACK_HOSTACCESSID";

        private const string HardwareIDContext = "HANDSTACK_HARDWARE_ID";

        public static bool IsPlaceholder(string? configuredValue)
        {
            return string.IsNullOrWhiteSpace(configuredValue) == true
                || string.Equals(configuredValue.Trim(), PlaceholderValue, StringComparison.OrdinalIgnoreCase) == true;
        }

        public static string Derive(string? configuredValue, Func<string?> machineIdProvider, Func<string?> hostNameProvider)
        {
            if (IsPlaceholder(configuredValue) == false)
            {
                return ToSha256Hex(configuredValue!);
            }

            var hostID = ReadUsableIdentifier(machineIdProvider);
            if (hostID == null)
            {
                hostID = ReadUsableIdentifier(hostNameProvider);
            }

            if (hostID == null)
            {
                return string.Empty;
            }

            return ToSha256Hex(hostID);
        }

        public static string DeriveHardwareID(Func<string?> machineIdProvider, Func<string?> hostNameProvider)
        {
            var hostID = ReadUsableIdentifier(machineIdProvider) ?? ReadUsableIdentifier(hostNameProvider);
            return hostID == null ? CreateRandom() : ToSha256Hex($"{HardwareIDContext}:{hostID}");
        }

        public static string CreateRandom()
        {
            return Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        }

        private static string? ReadUsableIdentifier(Func<string?> provider)
        {
            string? identifier;
            try
            {
                identifier = provider();
            }
            catch
            {
                return null;
            }

            if (IsPlaceholder(identifier) == true)
            {
                return null;
            }

            return identifier!.Trim();
        }

        private static string ToSha256Hex(string value)
        {
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        }
    }
}
