using System;
using System.Threading;
using System.Threading.Tasks;

using HandStack.Web.MessageContract.Message;

namespace apibridge.Encapsulation
{
    public interface IBridgeDataClient : IDisposable
    {
        Task ExecuteDynamicBridgeMap(DynamicRequest request, DynamicResponse response, CancellationToken cancellationToken = default);
    }
}
