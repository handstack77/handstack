using System;

namespace deploy.Security
{
    public static class ManagementKeyPolicy
    {
        public const int MinimumLength = 16;

        public static bool IsAcceptable(string? key)
        {
            var value = key?.Trim() ?? "";
            return value.Length == 0
                || (value.Length >= MinimumLength && value.Contains("CHANGE-THIS", StringComparison.OrdinalIgnoreCase) == false);
        }
    }
}
