namespace HandStack.Bootstrapper.Platform;

/// <summary>
/// Microsoft 공식 dotnet-install 스크립트로 .NET SDK를 설치한다. 모든 OS에서 동일하게
/// 동작하며, 패키지 매니저가 현재 어떤 버전을 제공하는지와 무관하게 특정 채널
/// (예: "10.0")을 정확히 고정해서 설치할 수 있다.
/// </summary>
internal static class DotNetInstallHelper
{
    public static async Task InstallViaScriptAsync(string channel)
    {
        if (await InstallChecks.IsDotNetSdkChannelInstalledAsync(channel))
        {
            Console.WriteLine($"  .NET SDK {channel} 채널이 이미 설치되어 있어 건너뜁니다.");
        }
        else if (OperatingSystem.IsWindows())
        {
            var scriptPath = Path.Combine(Path.GetTempPath(), "dotnet-install.ps1");

            await ProcessRunner.RunAsync(
                "powershell",
                $"-NoProfile -ExecutionPolicy Bypass -Command " +
                $"\"$ProgressPreference='SilentlyContinue'; Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile '{scriptPath}'\"");

            var installDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");

            await ProcessRunner.RunAsync(
                "powershell",
                $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" " +
                $"-Channel {channel} -InstallDir \"{installDir}\" -NoPath:$false");

            WindowsPath.PrependToProcessPath(installDir);
        }
        else
        {
            const string scriptPath = "/tmp/dotnet-install.sh";

            await ProcessRunner.RunAsync(
                "bash",
                $"-c \"curl -fsSL https://dot.net/v1/dotnet-install.sh -o {scriptPath} && chmod +x {scriptPath}\"");

            var installDir = OperatingSystem.IsMacOS() ? "/usr/local/share/dotnet" : "/usr/share/dotnet";
            var installCmd = $"{scriptPath} --channel {channel} --install-dir {installDir}";
            var linkCmd = $"ln -sf {installDir}/dotnet /usr/local/bin/dotnet";

            if (OperatingSystem.IsMacOS())
            {
                await ProcessRunner.RunAsync("sudo", $"bash -c \"{installCmd} && {linkCmd}\"");
            }
            else
            {
                await ProcessRunner.RunAsync("bash", $"-c \"{installCmd} && {linkCmd}\"");
            }
        }

        if (OperatingSystem.IsWindows())
        {
            var toolsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "tools");
            WindowsPath.PrependToProcessPath(toolsDir);
        }
    }
}
