using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using HandStack.Web.MessageContract.DataObject;
using HandStack.Web.MessageContract.Message;

using Microsoft.Extensions.DependencyInjection;

using transact.Entity;

namespace transact.Extensions
{
    internal static class PushTaskRunner
    {
        private static int currentPushTaskCount = 0;

        internal static bool TryStart(IServiceScopeFactory serviceScopeFactory, Serilog.ILogger logger, TransactionRequest request, TransactionResponse response, TransactionInfo transactionInfo, TransactionObject transactionObject, List<Model> businessModels, List<ModelInputContract> inputContracts, List<ModelOutputContract> outputContracts)
        {
            ArgumentNullException.ThrowIfNull(serviceScopeFactory);
            ArgumentNullException.ThrowIfNull(logger);

            var maxConcurrentPushTasks = ModuleConfiguration.SecurityHardening.MaxConcurrentPushTasks;
            var isLimited = maxConcurrentPushTasks > 0;
            if (isLimited == true && Interlocked.Increment(ref currentPushTaskCount) > maxConcurrentPushTasks)
            {
                Interlocked.Decrement(ref currentPushTaskCount);
                logger.Warning("[{LogCategory}] [{GlobalID}] " + $"PSH 동시 처리 한도 초과({maxConcurrentPushTasks})", "PushTaskRunner/TryStart", response.Transaction.GlobalID);
                return false;
            }

            var pushRequest = request.DeepCopy() ?? request;
            var pushResponse = response.DeepCopy() ?? response;
            var globalID = response.Transaction.GlobalID;

            _ = Task.Run(async () =>
            {
                try
                {
                    using var serviceScope = serviceScopeFactory.CreateScope();
                    var transactClient = serviceScope.ServiceProvider.GetRequiredService<TransactClient>();
                    var applicationResponse = await transactClient.ApplicationRequest(pushRequest, pushResponse, transactionInfo, transactionObject, businessModels, inputContracts, outputContracts, new ApplicationResponse());
                    if (string.IsNullOrWhiteSpace(applicationResponse.ExceptionText) == false)
                    {
                        logger.Error("[{LogCategory}] [{GlobalID}] " + $"PSH 실행 오류: {applicationResponse.ExceptionText}", "PushTaskRunner/TryStart", globalID);
                    }
                }
                catch (Exception exception)
                {
                    logger.Error(exception, "[{LogCategory}] [{GlobalID}] " + "PSH 실행 예외", "PushTaskRunner/TryStart", globalID);
                }
                finally
                {
                    if (isLimited == true)
                    {
                        Interlocked.Decrement(ref currentPushTaskCount);
                    }
                }
            });

            return true;
        }
    }
}
