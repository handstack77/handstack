using System;
using System.Linq;
using System.Text;

using deploy.Controllers;
using deploy.Options;
using deploy.Security;
using deploy.Services;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

using Serilog;

namespace deploy
{
    public class Program
    {
        private const string GenerateSigningKeyArgument = "--generate-signing-key";

        public static void Main(string[] args)
        {
            var generateSigningKey = args.Contains(GenerateSigningKeyArgument, StringComparer.OrdinalIgnoreCase);
            var builder = WebApplication.CreateBuilder(args.Where(item => string.Equals(item, GenerateSigningKeyArgument, StringComparison.OrdinalIgnoreCase) == false).ToArray());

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

            builder.Services
                .AddOptions<DeployOptions>()
                .Bind(builder.Configuration.GetSection(DeployOptions.SectionName))
                .Validate(
                    options => ManagementKeyPolicy.IsAcceptable(options.ManagementKey),
                    "Deploy:ManagementKey는 비워 두거나(업로드 거부) 16자 이상의 임의 값이어야 합니다. 예시값(CHANGE-THIS)은 사용할 수 없습니다.")
                .ValidateOnStart();

            builder.Services.AddControllers();

            builder.Services.Configure<FormOptions>(options =>
            {
                options.MultipartBodyLengthLimit = UpdatePackagesController.MaxUploadBytes;
            });

            builder.Services.AddSingleton<ManagementKeyValidator>();
            builder.Services.AddScoped<ManagementKeyActionFilter>();
            builder.Services.AddSingleton<IUpdatePackageRepositoryService, UpdatePackageRepositoryService>();
            builder.Services.AddSingleton<PackageSigningService>();

            if (OperatingSystem.IsWindows() == true)
            {
                builder.Host.UseWindowsService();
            }

            if (OperatingSystem.IsLinux() == true)
            {
                builder.Host.UseSystemd();
            }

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

            var repositoryService = app.Services.GetRequiredService<IUpdatePackageRepositoryService>();
            var signingService = app.Services.GetRequiredService<PackageSigningService>();
            if (generateSigningKey == true)
            {
                Environment.ExitCode = signingService.GenerateKeyPair() == true ? 0 : 1;
                Log.CloseAndFlush();
                return;
            }

            signingService.Initialize();
            if (app.Services.GetRequiredService<ManagementKeyValidator>().HasConfiguredKey() == false)
            {
                Log.Warning("Deploy:ManagementKey가 비어 있어 패키지 업로드를 거부합니다.");
            }

            Log.Information(
                "handstack-deploy starting. ContentRootPath={ContentRootPath}, PublicRootPath={PublicRootPath}, PublicRequestPath={PublicRequestPath}",
                app.Environment.ContentRootPath,
                repositoryService.PublicRootPath,
                "/" + repositoryService.PublicRequestPath);

            app.UseSerilogRequestLogging();
            app.UseDefaultFiles();
            app.UseStaticFiles();
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(repositoryService.PublicRootPath),
                RequestPath = "/" + repositoryService.PublicRequestPath,
                ServeUnknownFileTypes = true
            });

            app.MapControllers();
            app.Lifetime.ApplicationStopped.Register(Log.CloseAndFlush);
            app.Run();
        }
    }
}
