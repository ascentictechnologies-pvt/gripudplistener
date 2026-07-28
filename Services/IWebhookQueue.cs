using GoIpSmsServer.Models;

namespace GoIpSmsServer.Services;

public interface IWebhookQueue
{
    int Capacity { get; }
    int Count { get; }
    ValueTask EnqueueAsync(IncomingSms sms, CancellationToken cancellationToken);
    IAsyncEnumerable<IncomingSms> ReadAllAsync(CancellationToken cancellationToken);
    void Complete();
}
