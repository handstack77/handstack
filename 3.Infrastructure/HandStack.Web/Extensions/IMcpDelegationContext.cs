using HandStack.Web.MessageContract.DataObject;

namespace HandStack.Web.Extensions
{
    public interface IMcpDelegationContext
    {
        McpDelegationOptions Options { get; }

        BusinessContract? GetBusinessContract(string applicationID, string projectID, string transactionID);
    }
}
