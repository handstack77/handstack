using System;
using System.Threading;
using System.Threading.Tasks;

using apibridge.Encapsulation;

using HandStack.Web.MessageContract.Enumeration;
using HandStack.Web.MessageContract.Message;

using Mediator;

namespace apibridge.Events
{
    public class ApiBridgeRequest(object? request) : IRequest<object?>
    {
        public object? Request { get; set; } = request;
    }

    public class ApiBridgeRequestHandler(IBridgeDataClient dataClient) : IRequestHandler<ApiBridgeRequest, object?>
    {
        private readonly IBridgeDataClient dataClient = dataClient;

        public async ValueTask<object?> Handle(ApiBridgeRequest requestData, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(requestData);
            var response = new DynamicResponse { Acknowledge = AcknowledgeType.Failure };
            if (requestData.Request is not DynamicRequest request)
            {
                response.ExceptionText = "빈 요청. 요청 정보 확인 필요";
                return response;
            }

            response.CorrelationID = request.GlobalID;
            await dataClient.ExecuteDynamicBridgeMap(request, response, cancellationToken);
            return response;
        }
    }
}
