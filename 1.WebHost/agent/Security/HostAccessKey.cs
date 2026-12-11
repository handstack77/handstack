using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Win32;

namespace agent.Security
{
    public static class HostAccessKey
    {
        public const string PlaceholderValue = "HANDSTACK_HOSTACCESSID";

        public static bool IsPlaceholder(string? configuredValue)
        {
            return string.IsNullOrWhiteSpace(configuredValue) == true
                || string.Equals(configuredValue.Trim(), PlaceholderValue, StringComparison.OrdinalIgnoreCase) == true;
        }

        public static bool UsesDerivedKey(string? configuredValue)
        {
            return IsPlaceholder(configuredValue) == true
                || string.Equals(configuredValue!.Trim(), ToSha256Hex(PlaceholderValue), StringComparison.OrdinalIgnoreCase) == true;
        }

        public static string Resolve(string? configuredValue)
        {
            return Resolve(configuredValue, ReadMachineId, ReadHostName);
        }

        public static string Resolve(string? configuredValue, Func<string?> machineIdProvider, Func<string?> hostNameProvider)
        {
            if (UsesDerivedKey(configuredValue) == false)
            {
                return configuredValue!;
            }

            return Derive(string.Empty, machineIdProvider, hostNameProvider);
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

        public static string? ReadMachineId()
        {
            if (OperatingSystem.IsWindows())
            {
                return ReadWindowsMachineId();
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) == true)
            {
                return ReadLinuxMachineId();
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) == true)
            {
                return ReadMacMachineId();
            }

            return null;
        }

        public static string? ReadHostName()
        {
            var hostName = Environment.GetEnvironmentVariable("HOSTNAME");
            return string.IsNullOrWhiteSpace(hostName) == true ? Environment.MachineName : hostName;
        }

        [SupportedOSPlatform("windows")]
        private static string? ReadWindowsMachineId()
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue("MachineGuid")?.ToString();
        }

        private static string? ReadLinuxMachineId()
        {
            string[] paths = ["/etc/machine-id", "/var/lib/dbus/machine-id"];
            foreach (var path in paths)
            {
                if (File.Exists(path) == true)
                {
                    var id = File.ReadAllText(path).Trim();
                    if (string.IsNullOrWhiteSpace(id) == false)
                    {
                        return id;
                    }
                }
            }

            return null;
        }

        private static string? ReadMacMachineId()
        {
            var startInfo = new ProcessStartInfo("ioreg")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-rd1");
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add("IOPlatformExpertDevice");

            using var process = Process.Start(startInfo);
            if (process == null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();

            foreach (var line in output.Split('\n'))
            {
                if (line.Contains("IOPlatformUUID", StringComparison.Ordinal) == true)
                {
                    var separatorIndex = line.IndexOf('=');
                    if (separatorIndex >= 0)
                    {
                        return line[(separatorIndex + 1)..].Trim().Trim('"');
                    }
                }
            }

            return null;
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
