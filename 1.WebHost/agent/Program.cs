using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using agent.Options;
using agent.Security;
using agent.Services;

using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using Serilog;

namespace agent
{
    public class Program
    {
        private const string HashPasswordArgument = "--hash-password";

        public static void Main(string[] args)
        {
            ArgumentNullException.ThrowIfNull(args);
            if (args.Contains(HashPasswordArgument, StringComparer.OrdinalIgnoreCase) == true)
            {
                Environment.ExitCode = PrintPasswordHash();
                return;
            }

            string entryDirectoryPath = AppDomain.CurrentDomain.BaseDirectory;
            var builder = WebApplication.CreateBuilder(args);

            var loggerConfiguration = new LoggerConfiguration()
                .ReadFrom.Configuration(builder.Configuration);
            Log.Logger = loggerConfiguration.CreateLogger();

            builder.Host.UseSerilog((context, configuration) =>
            {
                configuration.ReadFrom.Configuration(context.Configuration);
            });

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;

            if (HasConfiguredUrls(args, builder.Configuration["urls"], Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) == false)
            {
                builder.WebHost.UseUrls("http://0.0.0.0:8422");
            }

            builder.Services
                .AddOptions<AgentOptions>()
                .Bind(builder.Configuration.GetSection(AgentOptions.SectionName))
                .Validate(
                    options => ManagementKeyPolicy.IsStrong(options.ManagementKey),
                    "Agent:ManagementKey(환경 변수 Agent__ManagementKey)에 16자 이상의 임의 값을 설정하세요. 예시값(CHANGE-THIS)은 사용할 수 없습니다.")
                .Validate(
                    options => options.HostBridge.Enabled == false || ManagementKeyPolicy.IsStrong(options.HostBridge.BridgeKey),
                    "Agent:HostBridge:Enabled=true이면 Agent:HostBridge:BridgeKey(환경 변수 Agent__HostBridge__BridgeKey)에 16자 이상의 임의 값을 설정하세요.")
                .ValidateOnStart();
            builder.Services
                .AddOptions<List<UserCredentialOptions>>()
                .Bind(builder.Configuration.GetSection("Users"))
                .ValidateOnStart();

            builder.Services.AddControllers().AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.PropertyNamingPolicy = null;
            });

            builder.Services
                .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(options =>
                {
                    options.Cookie.Name = "handstack-agent-auth";
                    options.Cookie.HttpOnly = true;
                    options.SlidingExpiration = true;
                    options.ExpireTimeSpan = TimeSpan.FromHours(20);
                    options.LoginPath = "/login.html";
                    options.AccessDeniedPath = "/login.html";
                });
            builder.Services.AddAuthorization();

            builder.Services.AddSingleton<ManagementKeyValidator>();
            builder.Services.AddSingleton<HostBridgeKeyValidator>();
            builder.Services.AddSingleton<UserCredentialValidator>();
            builder.Services.AddSingleton<ITargetProcessManager, TargetProcessManager>();
            builder.Services.AddScoped<ManagementKeyActionFilter>();
            builder.Services.AddScoped<HostBridgeKeyActionFilter>();
            builder.Services.AddSingleton<ITargetAuditLogger, TargetAuditLogger>();

            builder.Services.AddHttpClient("logger-module");
            builder.Services.AddHttpClient("ack-runtime");

            ConfigureServiceLifetime(builder.Host);

            bool useProxyForward = builder.Configuration.GetValue<bool>("UseForwardProxy");
            if (useProxyForward == true)
            {
                builder.Services.Configure<ForwardedHeadersOptions>(options =>
                {
                    options.ForwardedHeaders = ForwardedHeaders.All;
                    options.ForwardLimit = null;
                    foreach (var forwardProxyIP in builder.Configuration.GetSection("ForwardProxyIP").Get<string[]>() ?? [])
                    {
                        if (string.IsNullOrWhiteSpace(forwardProxyIP) == false)
                        {
                            if (forwardProxyIP.Contains('/') == true)
                            {
                                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(forwardProxyIP));
                            }
                            else
                            {
                                options.KnownProxies.Add(System.Net.IPAddress.Parse(forwardProxyIP));
                            }
                        }
                    }
                });
            }

            var app = builder.Build();
            if (useProxyForward == true)
            {
                app.UseForwardedHeaders();
            }

            var plainTextUserCount = app.Services.GetRequiredService<IOptionsMonitor<List<UserCredentialOptions>>>().CurrentValue
                .Count(user => string.IsNullOrWhiteSpace(user.PasswordHash) == true && string.IsNullOrWhiteSpace(user.Password) == false);
            if (plainTextUserCount > 0)
            {
                Log.Warning("평문 Password를 쓰는 계정이 {UserCount}개 있습니다. agent --hash-password로 만든 PasswordHash로 바꾸세요.", plainTextUserCount);
            }

            app.UseAuthentication();
            app.Use(async (context, next) =>
            {
                var path = context.Request.Path.Value ?? "";
                var isProtectedMainFile =
                    string.Equals(path, "/main.html", StringComparison.OrdinalIgnoreCase) == true ||
                    string.Equals(path, "/main.js", StringComparison.OrdinalIgnoreCase) == true ||
                    string.Equals(path, "/setting.html", StringComparison.OrdinalIgnoreCase) == true ||
                    string.Equals(path, "/setting.js", StringComparison.OrdinalIgnoreCase) == true;

                if (isProtectedMainFile == true && context.User.Identity?.IsAuthenticated != true)
                {
                    if (string.Equals(path, "/main.html", StringComparison.OrdinalIgnoreCase) == true
                        || string.Equals(path, "/setting.html", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        context.Response.Redirect("/login.html");
                        return;
                    }

                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                await next();
            });

            app.UseAuthorization();

            string contractsBasePath = Path.Combine(entryDirectoryPath, "Contracts");
            string contractViewPath = Path.Combine(contractsBasePath, "wwwroot", "HDS");
            string contractRequestPath = "view";
            if (!string.IsNullOrWhiteSpace(contractViewPath))
            {
                if (Directory.Exists(contractViewPath))
                {
                    app.UseStaticFiles(new StaticFileOptions
                    {
                        FileProvider = new PhysicalFileProvider(contractViewPath),
                        RequestPath = "/" + contractRequestPath,
                        ServeUnknownFileTypes = true
                    });
                }
            }

            app.UseStaticFiles();
            app.MapControllers();
            app.Lifetime.ApplicationStopped.Register(Log.CloseAndFlush);
            app.Run();
        }

        private static int PrintPasswordHash()
        {
            Console.InputEncoding = Encoding.UTF8;
            Console.OutputEncoding = Encoding.UTF8;

            Console.Error.Write("Password: ");
            var password = (Console.IsInputRedirected == true ? Console.ReadLine() : ReadMaskedLine())?.Trim() ?? "";
            if (password.Length == 0)
            {
                Console.Error.WriteLine("비밀번호가 비어 있습니다.");
                return 1;
            }

            Console.WriteLine(PasswordHash.Create(password));
            return 0;
        }

        private static string ReadMaskedLine()
        {
            var buffer = new StringBuilder();
            while (true)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter)
                {
                    Console.Error.WriteLine();
                    return buffer.ToString();
                }

                if (key.Key == ConsoleKey.Backspace)
                {
                    if (buffer.Length > 0)
                    {
                        buffer.Length--;
                    }
                }
                else if (char.IsControl(key.KeyChar) == false)
                {
                    buffer.Append(key.KeyChar);
                }
            }
        }

        private static void ConfigureServiceLifetime(IHostBuilder hostBuilder)
        {
            if (OperatingSystem.IsWindows() == true)
            {
                hostBuilder.UseWindowsService();
            }

            if (OperatingSystem.IsLinux() == true)
            {
                hostBuilder.UseSystemd();
            }
        }

        private static bool HasConfiguredUrls(string[] args, string? configuredUrls, string? aspNetCoreUrls)
        {
            if (string.IsNullOrWhiteSpace(configuredUrls) == false || string.IsNullOrWhiteSpace(aspNetCoreUrls) == false)
            {
                return true;
            }

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "--urls", StringComparison.OrdinalIgnoreCase) == true ||
                    arg.StartsWith("--urls=", StringComparison.OrdinalIgnoreCase) == true ||
                    arg.StartsWith("--urls:", StringComparison.OrdinalIgnoreCase) == true ||
                    arg.StartsWith("urls=", StringComparison.OrdinalIgnoreCase) == true ||
                    arg.StartsWith("urls:", StringComparison.OrdinalIgnoreCase) == true)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

