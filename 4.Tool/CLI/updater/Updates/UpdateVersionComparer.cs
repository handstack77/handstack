using System;
using System.Text.RegularExpressions;

namespace updater.Updates;

public static partial class UpdateVersionComparer
{
    private static readonly Regex VersionPattern = MyRegex();
    private static readonly Regex PackageVersionPattern = MyRegex1();

    public static int Compare(string? left, string? right)
    {
        var hasLeft = TryParse(left, out var leftVersion);
        var hasRight = TryParse(right, out var rightVersion);
        if (hasLeft == true && hasRight == true)
        {
            return leftVersion.CompareTo(rightVersion);
        }

        if (hasLeft == true)
        {
            return 1;
        }

        if (hasRight == true)
        {
            return -1;
        }

        return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParse(string? value, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(value) == true)
        {
            return false;
        }

        var match = VersionPattern.Match(value.Trim());
        if (match.Success == false)
        {
            return false;
        }

        if (int.TryParse(match.Groups["major"].Value, out var major) == false ||
            int.TryParse(match.Groups["minor"].Value, out var minor) == false)
        {
            return false;
        }

        var build = 0;
        if (match.Groups["build"].Success == true && int.TryParse(match.Groups["build"].Value, out build) == false)
        {
            return false;
        }

        var revision = 0;
        if (match.Groups["revision"].Success == true && int.TryParse(match.Groups["revision"].Value, out revision) == false)
        {
            return false;
        }

        version = new Version(major, minor, build, revision);
        return true;
    }

    public static bool TryExtractVersionFromPackageFileName(string? fileName, out string version)
    {
        version = string.Empty;
        if (string.IsNullOrWhiteSpace(fileName) == true)
        {
            return false;
        }

        var match = PackageVersionPattern.Match(fileName.Trim());
        if (match.Success == false)
        {
            return false;
        }

        version = match.Groups["version"].Value;
        return true;
    }

    [GeneratedRegex(@"^(?<major>\d+)\.(?<minor>\d+)(?:\.(?<build>\d+))?(?:\.(?<revision>\d+))?$", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex MyRegex();
    [GeneratedRegex(@"-(?<version>\d+\.\d+(?:\.\d+){0,2})\.zip$", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex MyRegex1();
}
