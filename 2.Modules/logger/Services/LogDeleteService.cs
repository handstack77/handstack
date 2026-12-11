using System;
using System.Threading;
using System.Threading.Tasks;

using logger.Encapsulation;
using logger.Entity;

using Microsoft.Extensions.Hosting;

using Serilog;

namespace logger.Services
{
    internal class LogDeleteService(ILogger logger, ILoggerClient loggerClient) : BackgroundService
    {
        private readonly ILogger logger = logger;

        private ILoggerClient loggerClient { get; } = loggerClient;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                logger.Verbose("[{LogCategory}] 거래 로그 삭제 시작", "LogDeleteService/ExecuteAsync");

                await loggerClient.Delete(stoppingToken);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(ModuleConfiguration.LogDeleteRepeatSecond), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}
