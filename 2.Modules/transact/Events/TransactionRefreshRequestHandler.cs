using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;
using HandStack.Web;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.Contract;
using HandStack.Web.MessageContract.DataObject;

using Mediator;

using transact.Entity;
using transact.Extensions;

namespace transact.Events
{
    public class TransactionRefreshRequest(string changeType, string filePath) : IRequest<bool>
    {
        public string ChangeType { get; } = changeType;

        public string FilePath { get; } = filePath;
    }

    public class TransactionRefreshRequestHandler(Serilog.ILogger logger) : IRequestHandler<TransactionRefreshRequest, bool>
    {
        private readonly Serilog.ILogger logger = logger;

        public ValueTask<bool> Handle(TransactionRefreshRequest request, CancellationToken cancellationToken)
        {
            var actionResult = false;
            ArgumentNullException.ThrowIfNull(request);
            var filePath = request.FilePath.TrimStart('/', '\\');
            if (filePath.Contains(':') == true || filePath.Split('/', '\\').Any(segment => segment.EndsWith('.') == true || segment.EndsWith(' ') == true))
            {
                logger.Warning("[{LogCategory}] 계약 파일 경로 확인 필요: {FilePath}", "Transaction/Refresh", filePath);
                return ValueTask.FromResult(false);
            }

            logger.Information("[{LogCategory}] " + $"WatcherChangeTypes: {request.ChangeType}, FilePath: {filePath}", "Transaction/Refresh");

            var fileInfo = new FileInfo(filePath);
            if (ModuleConfiguration.IsContractFileExtension(fileInfo.Extension) == false && fileInfo.Name != "publicTransactions.json")
            {
                return ValueTask.FromResult(false);
            }

            var businessContracts = TransactionMapper.BusinessMappings;
            lock (businessContracts)
            {
                var watcherChangeTypes = Enum.Parse<WatcherChangeTypes>(request.ChangeType);
                switch (watcherChangeTypes)
                {
                    case WatcherChangeTypes.Created:
                    case WatcherChangeTypes.Changed:
                        foreach (var basePath in ModuleConfiguration.ContractBasePath)
                        {
                            var businessFile = PathExtensions.Join(basePath, filePath);
                            if (System.IO.File.Exists(businessFile) == true)
                            {
                                var configData = System.IO.File.ReadAllText(businessFile);

                                var businessContract = BusinessContract.FromJson(configData);
                                if (businessContract != null)
                                {
                                    if (businessContracts.ContainsKey(businessFile) == true)
                                    {
                                        businessContracts.TryRemove(businessFile, out _);
                                    }

                                    fileInfo = new FileInfo(businessFile);
                                    businessContract.ApplicationID = string.IsNullOrWhiteSpace(businessContract.ApplicationID) ? (fileInfo.Directory?.Parent?.Name).ToStringSafe() : businessContract.ApplicationID;
                                    businessContract.ProjectID = string.IsNullOrWhiteSpace(businessContract.ProjectID) ? (fileInfo.Directory?.Name).ToStringSafe() : businessContract.ProjectID;
                                    businessContract.TransactionID = string.IsNullOrWhiteSpace(businessContract.TransactionID) ? fileInfo.Name.Replace(fileInfo.Extension, "") : businessContract.TransactionID;
                                    businessContract.TransactionProjectID = string.IsNullOrWhiteSpace(businessContract.TransactionProjectID) ? businessContract.ProjectID : businessContract.TransactionProjectID;

                                    businessContracts[businessFile] = businessContract;

                                    logger.Information("[{LogCategory}] " + $"Add Contract FilePath: {businessFile}", "Transaction/Refresh");
                                    actionResult = true;
                                    break;
                                }
                            }
                        }
                        break;
                    case WatcherChangeTypes.Deleted:
                        if (fileInfo.Name != "publicTransactions.json")
                        {
                            foreach (var basePath in ModuleConfiguration.ContractBasePath)
                            {
                                var itemPath = PathExtensions.Join(basePath, filePath);
                                if (TransactionMapper.Remove(itemPath) == true)
                                {
                                    logger.Information("[{LogCategory}] " + $"Delete Contract FilePath: {itemPath}", "Transaction/Refresh");

                                    actionResult = true;
                                    break;
                                }
                            }
                        }
                        break;
                }

                TransactionMapper.RefreshIndex();
            }

            return ValueTask.FromResult(actionResult);
        }
    }
}

