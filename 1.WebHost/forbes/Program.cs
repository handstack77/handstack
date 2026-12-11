using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using forbes.Extensions;
using HandStack.Core.ExtensionMethod;
using HandStack.Core.Helpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace forbes
{
    internal sealed partial class Program
    {
        public static async Task<int> Main(string[] args)
        {
            var debugOption = new Option<bool>("--debug")
            {
                Description = "디버그 모드로 연결 하기 위해 실행 지연을 시작 합니다. (기본값: false)",
                DefaultValueFactory = _ => false
            };

            var delayOption = new Option<int>("--delay")
            {
                Description = "지연 시간을 초 단위로 설정 합니다. (기본값: 10)",
                DefaultValueFactory = _ => 10
            };

            var rootCommand = new RootCommand();
            rootCommand.Options.Add(debugOption);
            rootCommand.Options.Add(delayOption);

            ParseResult argument = rootCommand.Parse(args);

            foreach (ParseError parseError in argument.Errors)
            {
                Console.Error.WriteLine(parseError.Message);
            }

            if (argument.Errors.Count > 0)
            {
                return 1;
            }

            bool debugMode = argument.GetValue(debugOption);
            int debugDelay = argument.GetValue(delayOption);

            if (debugMode && !Debugger.IsAttached)
            {
                WaitForDebuggerOrTimeout(debugDelay);
            }

            var builder = WebApplication.CreateBuilder(args);

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;

            builder.Configuration.AddJsonFile("sync-secrets.json", optional: true, reloadOnChange: true);
            string[] allowedOrigins = builder.Configuration.GetSection("AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
            builder.Services.AddCors(options =>
            {
                options.AddPolicy("StaticFilesCorsPolicy", policy =>
                {
                    if (allowedOrigins.Length > 0)
                    {
                        policy.WithOrigins(allowedOrigins)
                              .AllowAnyMethod()
                              .AllowAnyHeader()
                              .AllowCredentials();
                    }
                    else
                    {
                        policy.SetIsOriginAllowed(_ => false);
                    }
                });
            });
            builder.Services.AddControllers();
            builder.Services.AddDirectoryBrowser();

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

            string entryDirectoryPath = ExpandPathVariables(builder.Configuration["EntryDirectoryPath"] as string ?? "");
            if (string.IsNullOrWhiteSpace(entryDirectoryPath) || !Directory.Exists(entryDirectoryPath))
            {
                entryDirectoryPath = AppDomain.CurrentDomain.BaseDirectory;
            }

            TraceLogger.Init(entryDirectoryPath);
            TraceLogger.Info($"서버 시작 경로: {entryDirectoryPath}");

            await StartCodeSynchronization(builder.Configuration, entryDirectoryPath);

            string wwwRootBasePath = ResolveWWWRootBasePath(builder.Configuration, entryDirectoryPath);

            string contractViewPath = builder.Configuration["ContractViewPath"] ?? "";
            if (string.IsNullOrWhiteSpace(contractViewPath))
            {
                string contractsBasePath = ResolveContractsBasePath(builder.Configuration, entryDirectoryPath);
                if (Directory.Exists(contractsBasePath))
                {
                    contractViewPath = Path.Combine(contractsBasePath, "wwwroot", "HDS");
                }
            }
            string contractRequestPath = "view";
            bool isContractRequestPath = false;

            if (!string.IsNullOrWhiteSpace(contractViewPath))
            {
                if (Directory.Exists(contractViewPath))
                {
                    isContractRequestPath = true;
                    app.UseStaticFiles(new StaticFileOptions
                    {
                        FileProvider = new PhysicalFileProvider(contractViewPath),
                        RequestPath = "/" + contractRequestPath,
                        ServeUnknownFileTypes = true
                    });

                    TraceLogger.Info($"계약 파일 제공 경로: {contractViewPath}");
                    TraceLogger.Info($"계약 파일 요청 경로: /{contractRequestPath}");
                }
            }
            else
            {
                TraceLogger.Error($"ContractViewPath 경로를 찾을 수 없습니다: {contractViewPath}");
            }

            if (Directory.Exists(wwwRootBasePath))
            {
                app.UseCors("StaticFilesCorsPolicy");

                app.UseDefaultFiles(new DefaultFilesOptions
                {
                    FileProvider = new PhysicalFileProvider(wwwRootBasePath)
                });

                app.UseStaticFiles(new StaticFileOptions
                {
                    FileProvider = new PhysicalFileProvider(wwwRootBasePath),
                    RequestPath = "",
                    ServeUnknownFileTypes = true,
                    OnPrepareResponse = httpContext =>
                    {
                        if (isContractRequestPath && httpContext.Context.Request.Path.ToString().StartsWith($"/{contractRequestPath}/"))
                        {
                            httpContext.Context.Response.StatusCode = StatusCodes.Status404NotFound;
                            httpContext.Context.Response.ContentLength = 0;
                            httpContext.Context.Response.Body = Stream.Null;
                            return;
                        }

                        if (httpContext.Context.Request.Path.ToString().IndexOf("syn.loader.", StringComparison.OrdinalIgnoreCase) > -1)
                        {
                            if (!httpContext.Context.Response.Headers.ContainsKey("Cache-Control"))
                            {
                                httpContext.Context.Response.Headers.Append("Cache-Control", "no-cache, no-store");
                            }

                            if (!httpContext.Context.Response.Headers.ContainsKey("Expires"))
                            {
                                httpContext.Context.Response.Headers.Append("Expires", "-1");
                            }
                        }

                        httpContext.Context.Response.Headers.Remove("p3p");

                        httpContext.Context.Response.Headers.Append("p3p", "CP=\"ALL ADM DEV PSAi COM OUR OTRo STP IND ONL\"");
                    }
                });

                string libDirectoryPath = Path.Combine(wwwRootBasePath, "lib");
                if (Directory.Exists(libDirectoryPath))
                {
                    app.UseDirectoryBrowser(new DirectoryBrowserOptions
                    {
                        FileProvider = new PhysicalFileProvider(libDirectoryPath),
                        RequestPath = "/lib",
                        RedirectToAppendTrailingSlash = false
                    });

                    TraceLogger.Info($"디렉터리 탐색 활성화 경로: {libDirectoryPath}");
                }

                TraceLogger.Info($"정적 파일 제공 경로: {wwwRootBasePath}");
            }
            else
            {
                TraceLogger.Error($"WWWRootBasePath 경로를 찾을 수 없습니다: {wwwRootBasePath}");
            }

            app.MapControllers();
            await app.RunAsync();
            return 0;
        }

        private static async Task StartCodeSynchronization(ConfigurationManager configuration, string entryDirectoryPath)
        {
            string codeMergeMethod = configuration["CodeMegerMethod"] ?? configuration["CodeMergeMethod"] ?? "Manual";

            if (codeMergeMethod.Equals("Manual", StringComparison.OrdinalIgnoreCase))
            {
                TraceLogger.Info("CodeMegerMethod가 Manual 입니다. 코드 동기화를 수행하지 않습니다.");
                return;
            }

            if (codeMergeMethod.Equals("FileSync", StringComparison.OrdinalIgnoreCase))
            {
                StartContractFileMonitoringByFileSync(configuration, entryDirectoryPath);
                return;
            }

            if (codeMergeMethod.Equals("GitHub", StringComparison.OrdinalIgnoreCase))
            {
                await StartContractFileMonitoringByGitHub(configuration, entryDirectoryPath);
                return;
            }

            TraceLogger.Error($"알 수 없는 CodeMegerMethod 값입니다: {codeMergeMethod}. 코드 동기화를 수행하지 않습니다.");
        }

        private static void StartContractFileMonitoringByFileSync(ConfigurationManager configuration, string entryDirectoryPath)
        {
            string fileSyncServer = configuration["FileSyncServer"] ?? "";
            string fileSyncAccessToken = configuration["FileSyncAccessToken"] ?? "";
            if (string.IsNullOrWhiteSpace(fileSyncServer))
            {
                TraceLogger.Info("FileSyncServer 값이 비어 있어 FileSync 코드 동기화를 비활성화합니다.");
                return;
            }

            string contractsBasePath = ResolveContractsBasePath(configuration, entryDirectoryPath);
            if (!Directory.Exists(contractsBasePath))
            {
                TraceLogger.Error($"ContractsBasePath 경로를 찾을 수 없습니다: {contractsBasePath}");
                return;
            }

            foreach (var (ModuleName, RelativePath, Filter) in GetMonitorTargets())
            {
                string watchBasePath = Path.Combine(contractsBasePath, RelativePath);
                if (!Directory.Exists(watchBasePath))
                {
                    continue;
                }

                var fileSyncManager = new FileSyncManager(watchBasePath, Filter, fileSyncAccessToken);
                fileSyncManager.MonitoringFile += async (WatcherChangeTypes changeTypes, FileInfo fileInfo) =>
                {
                    if (!IsTargetContractFile(ModuleName, fileInfo) || changeTypes == WatcherChangeTypes.Deleted)
                    {
                        return;
                    }

                    string relativePath = GetRelativePath(fileInfo.FullName, watchBasePath);

                    var syncResult = await ContractSyncClient.UploadAndRefreshFromFileAsync(fileSyncServer, fileSyncAccessToken, ModuleName, changeTypes, relativePath, fileInfo.FullName);
                    if (!syncResult.Success)
                    {
                        TraceLogger.Error($"계약 동기화 실패. 모듈: {ModuleName}, 경로: {relativePath}, 메시지: {syncResult.Message}");
                    }
                    else
                    {
                        TraceLogger.Info($"계약 동기화 완료. 모듈: {ModuleName}, 경로: {relativePath}, 변경 유형: {changeTypes}");
                    }
                };

                fileSyncManager.Start();
                ForbesConfiguration.ContractFileSyncManagers.Add(fileSyncManager);
                TraceLogger.Info($"FileSync 계약 파일 모니터링 시작. 모듈: {ModuleName}, 경로: {watchBasePath}");
            }
        }

        private static async Task StartContractFileMonitoringByGitHub(ConfigurationManager configuration, string entryDirectoryPath)
        {
            string gitHubRepositoryOwner = configuration["GitHubRepositoryOwner"] ?? "";
            string gitHubRepositoryName = configuration["GitHubRepositoryName"] ?? "";
            string gitHubRepositoryBranch = configuration["GitHubRepositoryBranch"] ?? "main";
            string gitHubRepositoryBasePath = configuration["GitHubRepositoryBasePath"] ?? "Contracts";
            string userName = configuration["UserName"] ?? "";
            string userEmail = configuration["UserEmail"] ?? "";

            if (string.IsNullOrWhiteSpace(gitHubRepositoryOwner) || string.IsNullOrWhiteSpace(gitHubRepositoryName))
            {
                TraceLogger.Error("GitHubRepositoryOwner 또는 GitHubRepositoryName 값이 비어 있어 GitHub 코드 동기화를 비활성화합니다.");
                return;
            }

            var gitHubSyncManager = GitHubSyncManager.CreateFromConfiguration(configuration);

            string contractsBasePath = ResolveContractsBasePath(configuration, entryDirectoryPath);
            if (!Directory.Exists(contractsBasePath))
            {
                TraceLogger.Error($"ContractsBasePath 경로를 찾을 수 없습니다: {contractsBasePath}");
                return;
            }

            var monitorTargets = GetGitHubMonitorTargets();
            await SyncContractsFromGitHubOnStartupAsync(
                gitHubSyncManager,
                gitHubRepositoryOwner,
                gitHubRepositoryName,
                gitHubRepositoryBranch,
                gitHubRepositoryBasePath,
                contractsBasePath,
                monitorTargets,
                userName,
                userEmail);

            foreach (var (ModuleName, RelativePath, Filter) in monitorTargets)
            {
                string watchBasePath = Path.Combine(contractsBasePath, RelativePath);
                if (!Directory.Exists(watchBasePath))
                {
                    continue;
                }

                var fileSyncManager = new FileSyncManager(watchBasePath, Filter);
                fileSyncManager.MonitoringFile += async (WatcherChangeTypes changeTypes, FileInfo fileInfo) =>
                {
                    try
                    {
                        if (!IsTargetContractFile(ModuleName, fileInfo))
                        {
                            return;
                        }

                        string relativePath = GetRelativePath(fileInfo.FullName, watchBasePath);
                        string gitHubPath = BuildGitHubRepositoryPath(gitHubRepositoryBasePath, ModuleName, relativePath);
                        string commitMessage = BuildGitHubCommitMessage(ModuleName, changeTypes.ToString(), relativePath, userName, userEmail);

                        if (changeTypes == WatcherChangeTypes.Deleted)
                        {
                            await gitHubSyncManager.DeleteFileAsync(
                                gitHubRepositoryOwner,
                                gitHubRepositoryName,
                                gitHubRepositoryBranch,
                                gitHubPath,
                                commitMessage);

                            TraceLogger.Info($"GitHub 삭제 동기화 요청. 모듈: {ModuleName}, 경로: {gitHubPath}");
                            return;
                        }

                        if (!File.Exists(fileInfo.FullName))
                        {
                            return;
                        }

                        string fileContent = await File.ReadAllTextAsync(fileInfo.FullName);
                        await gitHubSyncManager.UpsertFileAsync(
                            gitHubRepositoryOwner,
                            gitHubRepositoryName,
                            gitHubRepositoryBranch,
                            gitHubPath,
                            fileContent,
                            commitMessage);

                        TraceLogger.Info($"GitHub 업로드 동기화 요청. 모듈: {ModuleName}, 경로: {gitHubPath}, 변경 유형: {changeTypes}");
                    }
                    catch (Exception exception)
                    {
                        TraceLogger.Error($"GitHub 동기화 처리 예외. 모듈: {ModuleName}, 파일: {fileInfo.FullName}, 메시지: {exception.Message}");
                    }
                };

                fileSyncManager.Start();
                ForbesConfiguration.ContractFileSyncManagers.Add(fileSyncManager);
                TraceLogger.Info($"GitHub 계약 파일 모니터링 시작. 모듈: {ModuleName}, 경로: {watchBasePath}");
            }
        }

        private static (string ModuleName, string RelativePath, string Filter)[] GetMonitorTargets()
        {
            return new (string ModuleName, string RelativePath, string Filter)[]
            {
                ("dbclient", "dbclient", "*.xml"),
                ("function", "function", "*.*"),
                ("transact", "transact", "*.json"),
                ("wwwroot", "wwwroot", "*.*")
            };
        }

        private static (string ModuleName, string RelativePath, string Filter)[] GetGitHubMonitorTargets()
        {
            return new (string ModuleName, string RelativePath, string Filter)[]
            {
                ("dbclient", "dbclient", "*.xml"),
                ("function", "function", "*.*"),
                ("transact", "transact", "*.json"),
                ("wwwroot", "wwwroot", "*.*")
            };
        }

        private static string ResolveContractsBasePath(ConfigurationManager configuration, string entryDirectoryPath)
        {
            string contractsBasePath = configuration["ContractsBasePath"] ?? "";
            contractsBasePath = ResolvePathSetting(contractsBasePath, entryDirectoryPath, "Contracts");

            return contractsBasePath;
        }

        private static string ResolveWWWRootBasePath(ConfigurationManager configuration, string entryDirectoryPath)
        {
            string wwwRootBasePath = configuration["WWWRootBasePath"] ?? "";
            wwwRootBasePath = ResolvePathSetting(wwwRootBasePath, entryDirectoryPath, "wwwroot");

            return wwwRootBasePath;
        }

        private static string ResolvePathSetting(string path, string entryDirectoryPath, string fallbackRelativePath)
        {
            string configuredPath = ExpandPathVariables(path);
            if (string.IsNullOrWhiteSpace(configuredPath) == true || HasUnresolvedEnvironmentVariable(configuredPath) == true)
            {
                configuredPath = fallbackRelativePath;
            }

            string basePath = ExpandPathVariables(entryDirectoryPath);
            if (string.IsNullOrWhiteSpace(basePath) == true)
            {
                basePath = AppContext.BaseDirectory;
            }

            if (Path.IsPathRooted(basePath) == false)
            {
                basePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, basePath));
            }
            else
            {
                basePath = Path.GetFullPath(basePath);
            }

            if (Path.IsPathRooted(configuredPath) == true)
            {
                return Path.GetFullPath(configuredPath);
            }

            return Path.GetFullPath(Path.Combine(basePath, configuredPath));
        }

        private static bool HasUnresolvedEnvironmentVariable(string path)
        {
            if (string.IsNullOrWhiteSpace(path) == true)
            {
                return false;
            }

            return MyRegex().IsMatch(path)
                || MyRegex1().IsMatch(path);
        }

        private static string ExpandPathVariables(string path)
        {
            List<string> unresolvedNames = [];
            string expandedPath = EnvironmentVariableHelper.Expand(path, unresolvedNames);
            if (unresolvedNames.Count > 0)
            {
                TraceLogger.Warning($"환경변수 치환 실패: {string.Join(", ", unresolvedNames)} 값이 없거나 비어 있어 원문을 유지합니다. 원본 경로: {path}");
            }

            return expandedPath;
        }

        private static string GetRelativePath(string fullFilePath, string basePath)
        {
            string relativePath = fullFilePath.Replace("\\", "/").Replace(basePath.Replace("\\", "/"), "");
            if (!relativePath.StartsWith('/'))
            {
                relativePath = "/" + relativePath;
            }

            return relativePath;
        }

        private static string BuildGitHubRepositoryPath(string basePath, string moduleName, string relativePath)
        {
            string modulePath = BuildGitHubModulePath(basePath, moduleName);
            string normalizedRelativePath = (relativePath ?? "").Replace("\\", "/").TrimStart('/');

            if (!string.IsNullOrWhiteSpace(modulePath))
            {
                return $"{modulePath}/{normalizedRelativePath}";
            }

            return $"{moduleName}/{normalizedRelativePath}";
        }

        private static string BuildGitHubModulePath(string basePath, string moduleName)
        {
            string prefix = (basePath ?? "").Replace("\\", "/").Trim('/');
            if (!string.IsNullOrWhiteSpace(prefix))
            {
                return $"{prefix}/{moduleName}";
            }

            return moduleName;
        }

        private static string GetRelativePathFromGitHubPath(string gitHubFilePath, string gitHubModulePath)
        {
            string normalizedFilePath = (gitHubFilePath ?? "").Replace("\\", "/");
            string normalizedModulePath = (gitHubModulePath ?? "").Replace("\\", "/").Trim('/');
            string modulePrefix = normalizedModulePath + "/";

            if (normalizedFilePath.StartsWith(modulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                normalizedFilePath = normalizedFilePath.SubstringSafe(modulePrefix.Length);
            }

            if (!normalizedFilePath.StartsWith('/'))
            {
                normalizedFilePath = "/" + normalizedFilePath;
            }

            return normalizedFilePath;
        }

        private static async Task SyncContractsFromGitHubOnStartupAsync(
            GitHubSyncManager gitHubSyncManager,
            string gitHubRepositoryOwner,
            string gitHubRepositoryName,
            string gitHubRepositoryBranch,
            string gitHubRepositoryBasePath,
            string contractsBasePath,
            (string ModuleName, string RelativePath, string Filter)[] monitorTargets,
            string userName,
            string userEmail)
        {
            TraceLogger.Info("GitHub 시작 동기화를 수행합니다.");
            foreach (var (ModuleName, RelativePath, _) in monitorTargets)
            {
                string localModulePath = Path.Combine(contractsBasePath, RelativePath);
                Directory.CreateDirectory(localModulePath);

                string gitHubModulePath = BuildGitHubModulePath(gitHubRepositoryBasePath, ModuleName);
                GitHubRepositoryListing repositoryListing = await gitHubSyncManager.GetRepositoryContentsRecursiveAsync(
                    gitHubRepositoryOwner,
                    gitHubRepositoryName,
                    gitHubRepositoryBranch,
                    gitHubModulePath);

                if (!repositoryListing.IsComplete)
                {
                    TraceLogger.Error($"GitHub 원격 파일 목록 조회가 완전하지 않아 시작 동기화를 건너뜁니다. 모듈: {ModuleName}, 경로: {gitHubModulePath}");
                    continue;
                }

                IReadOnlyList<GitHubRepositoryTreeItem> repositoryFiles = repositoryListing.Items;

                var remoteRelativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int updatedFileCount = 0;
                int deletedFileCount = 0;

                foreach (GitHubRepositoryTreeItem repositoryFile in repositoryFiles)
                {
                    var repositoryFileInfo = new FileInfo(repositoryFile.Path);
                    if (!IsTargetContractFile(ModuleName, repositoryFileInfo))
                    {
                        continue;
                    }

                    string relativePath = GetRelativePathFromGitHubPath(repositoryFile.Path, gitHubModulePath);
                    if (relativePath == "/")
                    {
                        continue;
                    }

                    remoteRelativePaths.Add(relativePath);

                    string localFilePath = Path.Combine(localModulePath, relativePath.TrimStart('/').Replace("/", Path.DirectorySeparatorChar.ToString()));
                    string? remoteContent = await gitHubSyncManager.GetFileTextContentAsync(
                        gitHubRepositoryOwner,
                        gitHubRepositoryName,
                        gitHubRepositoryBranch,
                        repositoryFile.Path);

                    if (remoteContent is null)
                    {
                        continue;
                    }

                    string? localDirectoryPath = Path.GetDirectoryName(localFilePath);
                    if (!string.IsNullOrWhiteSpace(localDirectoryPath))
                    {
                        Directory.CreateDirectory(localDirectoryPath);
                    }

                    bool shouldWrite = true;
                    if (File.Exists(localFilePath))
                    {
                        string localContent = await File.ReadAllTextAsync(localFilePath);
                        shouldWrite = !string.Equals(localContent, remoteContent, StringComparison.Ordinal);
                    }

                    if (shouldWrite)
                    {
                        await File.WriteAllTextAsync(localFilePath, remoteContent);
                        updatedFileCount++;
                    }
                }

                if (repositoryFiles.Count == 0)
                {
                    string defaultSubDirectoryPath = Path.Combine(localModulePath, "HDS");
                    Directory.CreateDirectory(defaultSubDirectoryPath);
                    TraceLogger.Info($"원격 파일이 없어 기본 하위 디렉터리를 생성했습니다. 모듈: {ModuleName}, 경로: {defaultSubDirectoryPath}");

                    int pushedLocalFileCount = 0;
                    foreach (string localFilePath in Directory.GetFiles(localModulePath, "*", SearchOption.AllDirectories))
                    {
                        var localFileInfo = new FileInfo(localFilePath);
                        if (!IsTargetContractFile(ModuleName, localFileInfo))
                        {
                            continue;
                        }

                        string relativePath = GetRelativePath(localFilePath, localModulePath);
                        string gitHubPath = BuildGitHubRepositoryPath(gitHubRepositoryBasePath, ModuleName, relativePath);
                        string fileContent = await File.ReadAllTextAsync(localFilePath);
                        string commitMessage = BuildGitHubCommitMessage(ModuleName, "초기 동기화 업로드", relativePath, userName, userEmail);

                        await gitHubSyncManager.UpsertFileAsync(
                            gitHubRepositoryOwner,
                            gitHubRepositoryName,
                            gitHubRepositoryBranch,
                            gitHubPath,
                            fileContent,
                            commitMessage);

                        pushedLocalFileCount++;
                    }

                    TraceLogger.Info($"원격 파일이 없어 로컬 파일 자동 업로드를 수행했습니다. 모듈: {ModuleName}, 업로드 파일 수: {pushedLocalFileCount}");
                    TraceLogger.Info($"GitHub 시작 동기화에서 원격 파일이 없어 삭제 단계는 건너뜁니다. 모듈: {ModuleName}");
                    TraceLogger.Info($"GitHub 시작 동기화 완료. 모듈: {ModuleName}, 갱신 파일 수: {updatedFileCount}, 삭제 파일 수: {deletedFileCount}");
                    continue;
                }

                foreach (string localFilePath in Directory.GetFiles(localModulePath, "*", SearchOption.AllDirectories))
                {
                    var localFileInfo = new FileInfo(localFilePath);
                    if (!IsTargetContractFile(ModuleName, localFileInfo))
                    {
                        continue;
                    }

                    string relativePath = GetRelativePath(localFilePath, localModulePath);
                    if (remoteRelativePaths.Contains(relativePath))
                    {
                        continue;
                    }

                    File.Delete(localFilePath);
                    deletedFileCount++;
                }

                TraceLogger.Info($"GitHub 시작 동기화 완료. 모듈: {ModuleName}, 갱신 파일 수: {updatedFileCount}, 삭제 파일 수: {deletedFileCount}");
            }
        }

        private static bool IsTargetContractFile(string moduleName, FileInfo fileInfo)
        {
            if (moduleName == "dbclient")
            {
                return fileInfo.Extension.Equals(".xml", StringComparison.OrdinalIgnoreCase);
            }

            if (moduleName == "transact")
            {
                return fileInfo.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase);
            }

            if (moduleName == "function")
            {
                return fileInfo.Name.StartsWith("featureMain", StringComparison.OrdinalIgnoreCase)
                    || fileInfo.Name.Equals("featureMeta.json", StringComparison.OrdinalIgnoreCase)
                    || fileInfo.Name.Equals("featureSQL.xml", StringComparison.OrdinalIgnoreCase);
            }

            if (moduleName == "wwwroot")
            {
                return true;
            }

            return false;
        }

        private static string BuildGitHubCommitMessage(string moduleName, string action, string relativePath, string userName, string userEmail)
        {
            string normalizedUserName = (userName ?? "").Trim();
            string normalizedUserEmail = (userEmail ?? "").Trim();
            string userSegment = "";

            if (!string.IsNullOrWhiteSpace(normalizedUserName) && !string.IsNullOrWhiteSpace(normalizedUserEmail))
            {
                userSegment = $" [user:{normalizedUserName}<{normalizedUserEmail}>]";
            }

            return $"{moduleName}: {action} {relativePath}{userSegment} [machine:{Environment.MachineName}]";
        }

        private static void WaitForDebuggerOrTimeout(int debugDelaySeconds)
        {
            var stopwatch = Stopwatch.StartNew();
            while (!Debugger.IsAttached && stopwatch.Elapsed.TotalSeconds < debugDelaySeconds)
            {
                if (Console.KeyAvailable && Console.ReadKey(true).Key == ConsoleKey.Escape)
                {
                    Console.WriteLine("디버거 연결을 건너뜁니다.");
                    break;
                }

                Thread.Sleep(100);
            }

            stopwatch.Stop();

            if (Debugger.IsAttached)
            {
                Console.WriteLine("디버거가 연결되었습니다!");
            }
            else
            {
                Console.WriteLine("디버거 없이 계속 진행합니다...");
            }
        }

        [GeneratedRegex(@"\$(\{[A-Za-z_][A-Za-z0-9_]*\}|[A-Za-z_][A-Za-z0-9_]*)")]
        private static partial Regex MyRegex();
        [GeneratedRegex(@"%[A-Za-z_][A-Za-z0-9_]*%")]
        private static partial Regex MyRegex1();
    }

    internal static class ForbesConfiguration
    {
        public static List<IDisposable> ContractFileSyncManagers { get; } = [];
    }

    internal static class TraceLogger
    {
        public static void Init(string directoryPath)
        {
            string logDirectory = Path.Join(directoryPath, "tracelog");
            if (!Directory.Exists(logDirectory))
            {
                Directory.CreateDirectory(logDirectory);
            }

            string logFilePath = Path.Join(logDirectory, $"trace-{DateTime.Now:yyyy-MM-dd}.log");
            if (Trace.Listeners.OfType<TextWriterTraceListener>().All(l => l.Name != "FileLogger"))
            {
                var fileListener = new TextWriterTraceListener(logFilePath, "FileLogger");
                Trace.Listeners.Add(fileListener);
                Trace.AutoFlush = true;
            }
        }

        private static void LogMessage(string level, string message)
        {
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            string log = $"[{timestamp}] [{level}] {message}";
            Trace.WriteLine(log);
            Console.WriteLine(log);
        }

        public static void Info(string message) => LogMessage("INFO", message);
        public static void Warning(string message) => LogMessage("WARN", message);
        public static void Debug(string message) => LogMessage("DEBUG", message);
        public static void Error(string message) => LogMessage("ERROR", message);
    }
}

