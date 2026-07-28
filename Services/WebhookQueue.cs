using System.Runtime.CompilerServices;
using System.Threading.Channels;
using GoIpSmsServer.Configuration;
using GoIpSmsServer.Models;
using Microsoft.Extensions.Options;

namespace GoIpSmsServer.Services;

public sealed class WebhookQueue : IWebhookQueue
{
    private readonly Channel<IncomingSms> _channel;
    private int _count;
    public int Capacity { get; }
    public int Count => Volatile.Read(ref _count);

    public WebhookQueue(IOptions<WebhookOptions> options)
    {
        Capacity = options.Value.QueueCapacity;
        _channel = Channel.CreateBounded<IncomingSms>(new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = options.Value.WorkerCount == 1,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
    }

    public async ValueTask EnqueueAsync(IncomingSms sms, CancellationToken cancellationToken)
    {
        await _channel.Writer.WriteAsync(sms, cancellationToken);
        Interlocked.Increment(ref _count);
    }

    public async IAsyncEnumerable<IncomingSms> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var sms in _channel.Reader.ReadAllAsync(cancellationToken))
        {
            Interlocked.Decrement(ref _count);
            yield return sms;
        }
    }

    public void Complete() => _channel.Writer.TryComplete();
}
