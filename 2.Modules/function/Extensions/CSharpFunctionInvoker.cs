using System;
using System.Data;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace function.Extensions
{
    internal static class CSharpFunctionInvoker
    {
        internal static async Task<object?> InvokeAsync(Func<object?> invoke)
        {
            var result = await Task.Factory.StartNew(invoke, CancellationToken.None, TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default).ConfigureAwait(false);
            if (result is Task<DataSet?> task)
            {
                await Task.WhenAny(task).ConfigureAwait(false);
                return task.Result;
            }

            return result;
        }

        internal static async Task<bool> WaitAsync(Task invocation, int millisecondsTimeout)
        {
            using var delayCancellation = new CancellationTokenSource();
            var completed = await Task.WhenAny(invocation, Task.Delay(millisecondsTimeout, delayCancellation.Token)).ConfigureAwait(false);
            delayCancellation.Cancel();
            return completed == invocation;
        }

        internal static void LogLateCompletion(Task invocation, Stopwatch stopwatch, Serilog.ILogger logger, string globalID, string queryID)
        {
            _ = invocation.ContinueWith(completed =>
            {
                logger.Warning(completed.Exception?.GetBaseException(), "[{LogCategory}] [{GlobalID}] 시간 초과로 응답한 함수의 실행이 끝났습니다. QueryID: {QueryID}, 상태: {Status}, 실행 시간: {ElapsedMilliseconds}ms",
                    "FunctionClient/InvokeFromFileAsync", globalID, queryID, completed.Status, stopwatch.ElapsedMilliseconds);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
