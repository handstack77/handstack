using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;
using HandStack.Web;
using HandStack.Web.MessageContract.Contract;
using HandStack.Web.MessageContract.DataObject;
using HandStack.Web.MessageContract.Message;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using Newtonsoft.Json;

using RestSharp;

using transact.Areas.transact.Controllers;
using transact.Entity;
using transact.Extensions;

using Xunit;

namespace Transact.Tests
{
    public sealed class ContractAuthorizationTests : IDisposable
    {
        private const string UserID = "tester";
        private const string ServiceToken = "service-token";
        private const string RejectedText = "BearerToken 역할 또는 정책 권한 확인 필요";

        private readonly string contractKey = $"TEST|{Guid.NewGuid():N}";
        private readonly bool previousUseApiAuthorize = ModuleConfiguration.UseApiAuthorize;
        private readonly string previousSystemID = ModuleConfiguration.SystemID;
        private readonly FrozenDictionary<string, FrozenSet<string>> previousAllowRequestTransactions = ModuleConfiguration.AllowRequestTransactions;

        public ContractAuthorizationTests()
        {
            ModuleConfiguration.UseApiAuthorize = true;
            ModuleConfiguration.SystemID = GlobalConfiguration.SystemID;
            ModuleConfiguration.AllowRequestTransactions = new Dictionary<string, FrozenSet<string>> { ["*"] = FrozenSet<string>.Empty }.ToFrozenDictionary();
        }

        public void Dispose()
        {
            TransactionMapper.BusinessMappings.TryRemove(contractKey, out _);
            TransactionMapper.RefreshIndex();
            ModuleConfiguration.UseApiAuthorize = previousUseApiAuthorize;
            ModuleConfiguration.SystemID = previousSystemID;
            ModuleConfiguration.AllowRequestTransactions = previousAllowRequestTransactions;
        }

        [Theory]
        [InlineData("Transaction", "User", false)]
        [InlineData("Transaction", "", false)]
        [InlineData("Transaction", "Manager", true)]
        [InlineData("Transaction", "Administrator", true)]
        [InlineData("Workflow", "User", false)]
        [InlineData("Workflow", "", false)]
        [InlineData("Workflow", "Manager", true)]
        [InlineData("Workflow", "Administrator", true)]
        public async Task RolesOnlyContractRequiresMatchingRole(string controller, string userRole, bool expected)
        {
            await AssertAuthorizationAsync(controller, new TransactionInfo { Roles = ["Manager"] }, userRole, "", expected);
        }

        [Theory]
        [InlineData("Transaction", "User", false)]
        [InlineData("Transaction", "Manager", true)]
        [InlineData("Workflow", "User", false)]
        [InlineData("Workflow", "Manager", true)]
        public async Task EmptyAuthorizeMethodStillChecksRoles(string controller, string userRole, bool expected)
        {
            await AssertAuthorizationAsync(controller, new TransactionInfo { Roles = ["Manager"], Policys = [], TransactionTokens = [], AuthorizeMethod = [] }, userRole, "", expected);
        }

        [Theory]
        [InlineData("Transaction", "User", false)]
        [InlineData("Transaction", "Auditor", true)]
        [InlineData("Workflow", "User", false)]
        [InlineData("Workflow", "Auditor", true)]
        public async Task CustomRoleNameRequiresExactMatch(string controller, string userRole, bool expected)
        {
            await AssertAuthorizationAsync(controller, new TransactionInfo { Roles = ["Auditor"], AuthorizeMethod = ["Role"] }, userRole, "", expected);
        }

        [Theory]
        [InlineData("Transaction", "Sales", false)]
        [InlineData("Transaction", "Finance", true)]
        [InlineData("Workflow", "Sales", false)]
        [InlineData("Workflow", "Finance", true)]
        public async Task PolicysOnlyContractRequiresMatchingClaim(string controller, string allowedDepartment, bool expected)
        {
            await AssertAuthorizationAsync(controller, new TransactionInfo { Policys = new() { ["Department"] = [allowedDepartment] } }, "User", "", expected);
        }

        [Theory]
        [InlineData("Transaction", "Manager", "Sales", true)]
        [InlineData("Transaction", "User", "Finance", true)]
        [InlineData("Transaction", "User", "Sales", false)]
        [InlineData("Workflow", "Manager", "Sales", true)]
        [InlineData("Workflow", "User", "Finance", true)]
        [InlineData("Workflow", "User", "Sales", false)]
        public async Task RolesAndPolicysAllowEitherMatch(string controller, string userRole, string allowedDepartment, bool expected)
        {
            await AssertAuthorizationAsync(controller, new TransactionInfo { Roles = ["Manager"], Policys = new() { ["Department"] = [allowedDepartment] } }, userRole, "", expected);
        }

        [Theory]
        [InlineData("Transaction", ServiceToken, true)]
        [InlineData("Transaction", "other-token", false)]
        [InlineData("Transaction", "", false)]
        [InlineData("Workflow", ServiceToken, true)]
        [InlineData("Workflow", "other-token", false)]
        [InlineData("Workflow", "", false)]
        public async Task TransactionTokenIsAlternativeToMismatchedRole(string controller, string transactionToken, bool expected)
        {
            await AssertAuthorizationAsync(controller, new TransactionInfo { Roles = ["Manager"], TransactionTokens = [ServiceToken] }, "User", transactionToken, expected);
        }

        [Theory]
        [InlineData("Transaction")]
        [InlineData("Workflow")]
        public async Task ContractWithoutConditionsAllowsAuthenticatedUser(string controller)
        {
            await AssertAuthorizationAsync(controller, new TransactionInfo(), "User", "", true);
        }

        private async Task AssertAuthorizationAsync(string controller, TransactionInfo service, string userRole, string transactionToken, bool expected)
        {
            var exceptionText = await ExecuteAsync(controller, service, userRole, transactionToken);
            if (expected == false)
            {
                Assert.Equal(RejectedText, exceptionText);
            }
            else if (controller == "Workflow")
            {
                Assert.Contains("TransactionID 'MISSING' 계약 확인 필요", exceptionText);
            }
            else
            {
                Assert.Equal("거래 라우팅 경로 확인 필요", exceptionText);
            }
        }

        private async Task<string> ExecuteAsync(string controller, TransactionInfo service, string userRole, string transactionToken)
        {
            service.ServiceID = "LD01";
            service.Authorize = true;
            service.ReturnType = "Json";
            if (controller == "Workflow")
            {
                service.CommandType = "W";
                service.WorkflowSteps = [new WorkflowStep { StepID = "S1", TransactionID = "MISSING", ServiceID = "LD01", CommandType = "D" }];
            }
            else
            {
                service.CommandType = "D";
                service.RoutingCommandUri = "unroutable";
            }

            var projectID = contractKey[^8..];
            TransactionMapper.BusinessMappings[contractKey] = new BusinessContract
            {
                ApplicationID = "TEST",
                ProjectID = projectID,
                TransactionID = "TST010",
                Services = [service]
            };
            TransactionMapper.RefreshIndex();

            var request = new TransactionRequest
            {
                Action = "SYN",
                Kind = "BIZ",
                Environment = "D",
                AccessToken = CreateAccessToken(userRole)
            };
            request.System.ProgramID = "TEST";
            request.System.Routes = [new Route { SystemID = ModuleConfiguration.SystemID }];
            request.Transaction.GlobalID = Guid.NewGuid().ToString("N");
            request.Transaction.BusinessID = projectID;
            request.Transaction.TransactionID = "TST010";
            request.Transaction.FunctionID = "LD01";
            request.Transaction.ScreenID = "TST010";
            request.Transaction.OperatorID = UserID;
            request.Transaction.DataFormat = "J";
            request.Transaction.TransactionToken = transactionToken;

            var httpContext = new DefaultHttpContext();
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
            httpContext.Request.Scheme = "http";
            httpContext.Request.Host = new HostString("handstack.example");
            var controllerContext = new ControllerContext { HttpContext = httpContext };

            var logger = Serilog.Core.Logger.None;
            var loggerClient = new TransactLoggerClient(logger);
            using var restClient = new RestClient();
            var transactClient = new TransactClient(logger, loggerClient, null!, restClient);
            var result = controller == "Workflow"
                ? await new WorkflowController(null!, logger, loggerClient, transactClient) { ControllerContext = controllerContext }.Execute(request)
                : await new TransactionController(null!, null!, logger, loggerClient, transactClient, null!, null!) { ControllerContext = controllerContext }.Execute(request);

            var content = Assert.IsType<ContentResult>(result);
            var response = JsonConvert.DeserializeObject<TransactionResponse>(content.Content!);
            Assert.NotNull(response);
            return response.ExceptionText;
        }

        private static string CreateAccessToken(string userRole)
        {
            var bearerToken = new BearerToken
            {
                ExpiredAt = DateTime.UtcNow.AddMinutes(5),
                Policy = new Policy
                {
                    UserID = UserID,
                    Roles = userRole == "" ? [] : [userRole],
                    Claims = new() { ["Department"] = "Finance" }
                }
            };
            var signature = (GlobalConfiguration.HostAccessID + UserID).ToSHA256().PaddingRight(32);
            return $"{UserID.EncodeBase64()}.{JsonConvert.SerializeObject(bearerToken).EncryptAES(signature)}";
        }
    }
}
