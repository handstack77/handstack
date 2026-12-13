using System;

namespace agent.Security
{
    public static class ManagementKeyPolicy
    {
        public const int MinimumLength = 16;

        public static bool IsStrong(string? key)
        {
            var value = key?.Trim() ?? "";
            return value.Length >= MinimumLength && value.Contains("CHANGE-THIS", StringComparison.OrdinalIgnoreCase) == false;
        }
    }
}
