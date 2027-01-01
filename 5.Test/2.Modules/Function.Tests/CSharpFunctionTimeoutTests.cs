using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using function.DataClient;
using function.Entity;
using function.Extensions;

using HandStack.Web.ApiClient;
using HandStack.Web.MessageContract.DataObject;
using HandStack.Web.MessageContract.Enumeration;
using HandStack.Web.MessageContract.Message;

using Microsoft.AspNetCore.Http;

using Serilog;
using Serilog.Core;
using Serilog.Events;

using Xunit;

namespace Function.Tests
{
    public sealed class CSharpFunctionTimeoutTests : IDisposable
    {
        private const string TimeoutText = "TimeoutException - '1000' 실행 시간 초과";

        private readonly string baseDirectory = Directory.CreateTempSubdirectory("handstack-function-tests-").FullName;
        private readonly string gateName = "Function.Tests." + Guid.NewGuid().ToString("N");
        private readonly ManualResetEventSlim gate = new();
        private readonly ConcurrentQueue<LogEvent> logEvents = new();
        private readonly Logger logger;
        private readonly FunctionLoggerClient loggerClient;
        private readonly FunctionClient client;

        public CSharpFunctionTimeoutTests()
        {
            ModuleConfiguration.CSharpFunctionLogBasePath = Path.Combine(baseDirectory, "log");
            AppDomain.CurrentDomain.SetData(gateName, gate);
            logger = new LoggerConfiguration().WriteTo.Sink(new QueueSink(logEvents)).CreateLogger();
            loggerClient = new FunctionLoggerClient(logger);
            client = new FunctionClient(new HttpContextAccessor(), null!, logger, loggerClient, new TransactionClient(logger));
        }

        [Fact]
        public async Task BlockingSyncFunctionReturnsTimeoutError()
        {
            var response = await Execute("DataSet", $"{WaitGate} return Result();");

            Assert.False(gate.IsSet);
            Assert.Equal(TimeoutText, response.ExceptionText);
            Assert.Null(response.ResultJson);
        }

        [Fact]
        public async Task AsyncFunctionBlockingBeforeFirstAwaitReturnsTimeoutError()
        {
            var response = await Execute("async Task<DataSet>", $"{WaitGate} await Task.Yield(); return Result();");

            Assert.Equal(TimeoutText, response.ExceptionText);
        }

        [Fact]
        public async Task AsyncFunctionReturnsTimeoutError()
        {
            var response = await Execute("async Task<DataSet>", "await Task.Delay(10000); return Result();");

            Assert.Equal(TimeoutText, response.ExceptionText);
        }

        [Fact]
        public async Task TimedOutFunctionRunsToEndAndIsLogged()
        {
            await Execute("DataSet", $"{WaitGate} throw new InvalidOperationException(\"late failure\");");
            Assert.DoesNotContain(logEvents, IsLateCompletion);

            gate.Set();

            Assert.True(SpinWait.SpinUntil(() => logEvents.Any(IsLateCompletion), TimeSpan.FromSeconds(10)));
            Assert.Contains("late failure", logEvents.First(IsLateCompletion).Exception?.ToString());
        }

        [Theory]
        [InlineData("DataSet", "return Result();")]
        [InlineData("async Task<DataSet>", "await Task.Yield(); return Result();")]
        public async Task CompletedFunctionReturnsResult(string returnType, string body)
        {
            var response = await Execute(returnType, body);

            Assert.True(string.IsNullOrEmpty(response.ExceptionText), response.ExceptionText);
            Assert.Equal("{\"Table1\":[{\"Value\":\"ok\"}]}", response.ResultJson);
        }

        [Theory]
        [InlineData("DataSet", "throw new InvalidOperationException(\"boom\");", "Exception has been thrown by the target of an invocation.")]
        [InlineData("async Task<DataSet>", "await Task.Yield(); throw new InvalidOperationException(\"boom\");", "One or more errors occurred. (boom)")]
        public async Task FunctionExceptionKeepsErrorText(string returnType, string body, string expected)
        {
            var response = await Execute(returnType, body);

            Assert.EndsWith($"Exception: '{expected}'", response.ExceptionText);
        }

        private string WaitGate => $"((ManualResetEventSlim)AppDomain.CurrentDomain.GetData(\"{gateName}\")).Wait(10000);";

        private static bool IsLateCompletion(LogEvent logEvent) => logEvent.Properties.ContainsKey("ElapsedMilliseconds");

        private async Task<DynamicResponse> Execute(string returnType, string body)
        {
            var transactionID = "T" + Guid.NewGuid().ToString("N")[..12];
            var directory = Directory.CreateDirectory(Path.Combine(baseDirectory, transactionID)).FullName;
            var programPath = Path.Combine(directory, "featureMain.cs");
            File.WriteAllText(programPath, $$"""
                using System;
                using System.Collections.Generic;
                using System.Data;
                using System.Threading;
                using System.Threading.Tasks;
                using HandStack.Web.MessageContract.DataObject;

                namespace Sample
                {
                    public class {{transactionID}}
                    {
                        public {{returnType}} GF01(List<DynamicParameter> dynamicParameters, DataContext dataContext)
                        {
                            {{body}}
                        }

                        private static DataSet Result()
                        {
                            var table = new DataTable();
                            table.Columns.Add("Value", typeof(string));
                            table.Rows.Add("ok");
                            var result = new DataSet();
                            result.Tables.Add(table);
                            return result;
                        }
                    }
                }
                """);

            var queryID = $"TST|TST|{transactionID}|GF01";
            FunctionMapper.ScriptMappings[queryID] = new ModuleScriptMap
            {
                ApplicationID = "TST",
                ProjectID = "TST",
                TransactionID = transactionID,
                ScriptID = "GF01",
                LanguageType = "csharp",
                ProgramPath = programPath,
                EntryType = $"Sample.{transactionID}",
                EntryMethod = "GF01",
                Timeout = 1,
                ModuleParameters = []
            };

            var request = new DynamicRequest
            {
                GlobalID = transactionID,
                ReturnType = ExecuteDynamicTypeObject.DynamicJson,
                DynamicObjects = [new QueryObject { QueryID = queryID, Parameters = [] }]
            };
            var response = new DynamicResponse();
            try
            {
                await client.ExecuteScriptMap(request, response);
            }
            finally
            {
                FunctionMapper.ScriptMappings.TryRemove(queryID, out _);
            }

            return response;
        }

        public void Dispose()
        {
            gate.Set();
            AppDomain.CurrentDomain.SetData(gateName, null);
            loggerClient.Dispose();
            logger.Dispose();
            try
            {
                Directory.Delete(baseDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        private sealed class QueueSink(ConcurrentQueue<LogEvent> logEvents) : ILogEventSink
        {
            public void Emit(LogEvent logEvent) => logEvents.Enqueue(logEvent);
        }
    }
}
