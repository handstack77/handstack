using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using apibridge.Entity;
using apibridge.Extensions;

using Mediator;

namespace apibridge.Events
{
    public class ApiBridgeRefreshRequest(string changeType, string fullPath) : IRequest<bool>
    {
        public string ChangeType { get; } = changeType;

        public string FullPath { get; } = fullPath;
    }

    public class ApiBridgeRefreshRequestHandler(Serilog.ILogger logger) : IRequestHandler<ApiBridgeRefreshRequest, bool>
    {
        private readonly Serilog.ILogger logger = logger;

        public ValueTask<bool> Handle(ApiBridgeRefreshRequest request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            var fullPath = Path.GetFullPath(request.FullPath);
            var changeType = Enum.Parse<WatcherChangeTypes>(request.ChangeType);
            logger.Information("[{LogCategory}] WatcherChangeTypes: {ChangeType}, FilePath: {FilePath}", "ApiBridge/Refresh", request.ChangeType, fullPath);

            if (ApiServerRegistry.IsDefinitionFile(fullPath))
            {
                return ValueTask.FromResult(ApiServerRegistry.ReloadFile(fullPath, logger));
            }

            var extension = Path.GetExtension(fullPath);
            if (ModuleConfiguration.IsContractFileExtension(extension) == false)
            {
                return ValueTask.FromResult(false);
            }

            if (ModuleConfiguration.ContractBasePath.Any(basePath => BridgeMapper.IsInsideBasePath(basePath, fullPath)) == false)
            {
                logger.Warning("[{LogCategory}] 계약 파일 경로 확인 필요: {FilePath}", "ApiBridge/Refresh", fullPath);
                return ValueTask.FromResult(false);
            }

            var fileInfo = new FileInfo(fullPath);
            var applicationID = fileInfo.Directory?.Parent?.Name ?? "";
            var projectID = fileInfo.Directory?.Name ?? "";
            var transactionID = Path.GetFileNameWithoutExtension(fileInfo.Name);
            BridgeMapper.RemoveTransaction(applicationID, projectID, transactionID);
            if (changeType == WatcherChangeTypes.Deleted)
            {
                return ValueTask.FromResult(true);
            }

            return ValueTask.FromResult(BridgeMapper.AddBridgeMapFile(fullPath, true, logger));
        }
    }
}
