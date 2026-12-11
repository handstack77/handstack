using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;
using HandStack.Web;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Serilog;

namespace ack
{
    public class ApplicationManager
    {
        private static ApplicationManager? applicationManager;
        private CancellationTokenSource? cancellationTokenSource;
        private IHost? host;
        private const int GracefulShutdownSeconds = 25;
        private const int ForceKillSeconds = 30;

        private bool isServiceRunning;
        private int isStopRequested;

        public bool IsServiceRunning => isServiceRunning;

        public bool IsStopRequested => Volatile.Read(ref isStopRequested) == 1;

        public ApplicationManager()
        {
            isServiceRunning = false;
        }

        public static string PortInUseHintCommand(int port)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) == true)
            {
                return $"netstat -ano | findstr :{port}";
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) == true)
            {
                return $"lsof -nP -iTCP:{port} -sTCP:LISTEN";
            }
            else
            {
                return $"ss -lptn 'sport = :{port}'";
            }
        }

        public static ApplicationManager Load()
        {
            applicationManager ??= new ApplicationManager();

            return applicationManager;
        }

        public async Task StartAsync(int port, string[] args, IConfigurationRoot configuration)
        {
            if (isServiceRunning == true)
            {
                return;
            }

            if (cancellationTokenSource != null && cancellationTokenSource.IsCancellationRequested == true)
            {
                return;
            }

            cancellationTokenSource = new CancellationTokenSource();
            if (IsStopRequested == true)
            {
                return;
            }

            cancellationTokenSource.Token.ThrowIfCancellationRequested();
            isServiceRunning = true;

            if (Array.Exists(args, p => p == "--showenv") == true)
            {
                Log.Information($"Bootstrapping IConfigurationRoot.... {GlobalConfiguration.BootstrappingVariables(configuration)}");
            }

            host = CreateWebHostBuilder(port, args).Build();
            host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(() => StartupSummary.Write(host.Services));

            using (var scope = host.Services.CreateScope())
            {
                var services = scope.ServiceProvider;
                var environment = services.GetService<IWebHostEnvironment>();

                if (environment != null)
                {
                    Log.Information($"Bootstrapping IWebHostEnvironment... {GlobalConfiguration.BootstrappingVariables(environment)}");
                }
            }

            GlobalConfiguration.ServerLocalIP = GetLocalIPv4Address();
            if (string.IsNullOrWhiteSpace(GlobalConfiguration.ServerDevCertFilePath) == true)
            {
                Log.Information($"ack LocalIP: {GlobalConfiguration.ServerLocalIP}, Port: {port}, ProxyBasePath: {GlobalConfiguration.ProxyBasePath} Start...");
            }
            else
            {
                Log.Information($"ack LocalIP: {GlobalConfiguration.ServerLocalIP}, Port: {port}, ProxyBasePath: {GlobalConfiguration.ProxyBasePath}, SslPort: {GlobalConfiguration.ServerDevCertSslPort} Start...");
            }

            GlobalConfiguration.IsRunning = true;
            await host.RunAsync(cancellationTokenSource.Token);
            host.Dispose();
        }

        public static string GetLocalIPv4Address()
        {
            string localIp = "127.0.0.1";

            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus == OperationalStatus.Up &&
                        (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                         ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) &&
                        ni.Name.Contains("Loopback") == false)
                    {
                        IPInterfaceProperties ipProps = ni.GetIPProperties();
                        foreach (UnicastIPAddressInformation ip in ipProps.UnicastAddresses)
                        {
                            if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                            {
                                if (!IPAddress.IsLoopback(ip.Address))
                                {
                                    return ip.Address.ToString();
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"IP 주소를 가져오는 중 오류 발생: {ex.Message}");
            }

            return localIp;
        }

        public void Stop()
        {
            if (Interlocked.Exchange(ref isStopRequested, 1) == 1)
            {
                return;
            }

            isServiceRunning = false;
            Log.Information($"ack Stop...");
            StartForceKillWatchdog();
            cancellationTokenSource?.Cancel();
        }

        private static void StartForceKillWatchdog()
        {
            var watchdog = new Thread(() =>
            {
                Thread.Sleep(TimeSpan.FromSeconds(ForceKillSeconds));
                Log.Warning($"정상 종료가 {ForceKillSeconds}초 안에 끝나지 않아 프로세스를 강제 종료합니다");
                Log.CloseAndFlush();
                Process.GetCurrentProcess().Kill();
            })
            {
                IsBackground = true,
                Name = "ForceKillWatchdog"
            };
            watchdog.Start();
        }

        /// <summary>
        /// GlobalConfiguration.ProcessName이 지정된 경우 Serilog File 싱크의 path 파일명 앞에 "{ProcessName}_"를 붙입니다.
        /// 부트스트랩 로거(Program)와 호스트 로거(UseSerilog)가 같은 로그 파일을 사용하도록 두 설정 모두에 호출합니다.
        /// 한 설정 인스턴스에는 한 번만 호출해야 접두사가 중복되지 않습니다.
        /// </summary>
        public static void ApplyProcessNameToLogPath(IConfiguration configuration)
        {
            if (string.IsNullOrWhiteSpace(GlobalConfiguration.ProcessName) == true)
            {
                return;
            }

            var writeToSection = configuration.GetSection("Serilog:WriteTo");
            foreach (var childSection in writeToSection.GetChildren())
            {
                var sinkName = childSection.GetValue<string>("Name");
                if (sinkName == "File")
                {
                    var sinkFilePath = childSection.GetValue<string>("Args:path");
                    if (string.IsNullOrWhiteSpace(sinkFilePath) == false)
                    {
                        var fileInfo = new FileInfo(sinkFilePath);
                        if (string.IsNullOrWhiteSpace(fileInfo.DirectoryName) == false)
                        {
                            if (fileInfo.Directory?.Exists == false)
                            {
                                Directory.CreateDirectory(fileInfo.DirectoryName);
                            }

                            var newPath = PathExtensions.Combine(fileInfo.DirectoryName, $"{GlobalConfiguration.ProcessName}_{fileInfo.Name}");
                            configuration[$"Serilog:WriteTo:{childSection.Key}:Args:path"] = newPath;
                        }
                    }
                }
            }
        }

        public static IHostBuilder CreateWebHostBuilder(int port, string[] args)
        {
            return Host.CreateDefaultBuilder(args)
                .UseContentRoot(GlobalConfiguration.EntryBasePath)
                .ConfigureAppConfiguration((context, config) => config.UsePlatformSettings(GlobalConfiguration.EntryBasePath))
                .UseSerilog((context, config) =>
                {
                    ApplyProcessNameToLogPath(context.Configuration);
                    config.ReadFrom.Configuration(context.Configuration)
                        .WriteTo.Sink(StartupSummary.Counter);
                })
                .ConfigureServices((context, services) =>
                {
                    var kestrelSection = context.Configuration.GetSection("Kestrel");
                    services.Configure<KestrelServerOptions>(kestrelSection);
                    services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(GracefulShutdownSeconds));
                })
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.UseStartup<Startup>();
                    webBuilder.UseKestrel((options) =>
                    {
                        options.ListenAnyIP(port);
                        if (string.IsNullOrWhiteSpace(GlobalConfiguration.ServerDevCertFilePath) == false && File.Exists(GlobalConfiguration.ServerDevCertFilePath) == true)
                        {
                            if (SocketExtensions.PortInUse(GlobalConfiguration.ServerDevCertSslPort) == true)
                            {
                                Log.Error($"{GlobalConfiguration.ServerDevCertSslPort} SSL 포트는 이미 사용중입니다. 참고 명령어) {PortInUseHintCommand(GlobalConfiguration.ServerDevCertSslPort)}");
                            }
                            else
                            {
                                try
                                {
                                    options.ListenAnyIP(GlobalConfiguration.ServerDevCertSslPort, listenOptions =>
                                    {
                                        listenOptions.UseHttps(GlobalConfiguration.ServerDevCertFilePath, GlobalConfiguration.ServerDevCertPassword);
                                    });
                                }
                                catch (Exception exception)
                                {
                                    Log.Error(exception, $"HTTPS 인증서 확인 필요. SslPort: {GlobalConfiguration.ServerDevCertSslPort}, FilePath: {GlobalConfiguration.ServerDevCertFilePath}");
                                }
                            }
                        }
                        options.AddServerHeader = false;
                    });
                })
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddConsole();
                })
                .UseWindowsService()
                .UseSystemd();
        }
    }
}
