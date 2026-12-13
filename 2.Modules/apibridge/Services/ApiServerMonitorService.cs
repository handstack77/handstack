using System;
using System.Threading;
using System.Threading.Tasks;

using apibridge.Entity;

using Microsoft.Extensions.Hosting;

namespace apibridge.Services
{
    internal sealed class ApiServerMonitorService(ApiServerSupervisor supervisor, Serilog.ILogger logger) : BackgroundService
    {
        private readonly ApiServerSupervisor supervisor = supervisor;
        private readonly Serilog.ILogger logger = logger;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                supervisor.RestoreStates();
                await supervisor.MonitorAsync(stoppingToken);
                await supervisor.AutoStartAsync(stoppingToken);

                while (stoppingToken.IsCancellationRequested == false)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(2, ModuleConfiguration.HealthCheckIntervalSeconds)), stoppingToken);
                    await supervisor.MonitorAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                logger.Error(exception, "[{LogCategory}] apibridge 서버 감시 중단", "ApiServerMonitorService/ExecuteAsync");
            }
        }
    }
}
