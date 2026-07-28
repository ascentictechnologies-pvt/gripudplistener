using GoIpSmsServer.Configuration;
using GoIpSmsServer.Models;
using Microsoft.Extensions.Options;

namespace GoIpSmsServer.Services;

public sealed class DeadLetterStore
{
    private readonly object _gate = new();
    private readonly Queue<DeadLetterItem> _items = new();
    private readonly int _capacity;
    public DeadLetterStore(IOptions<WebhookOptions> options) => _capacity = options.Value.DeadLetterCapacity;
    public int Count { get { lock (_gate) return _items.Count; } }
    public void Add(DeadLetterItem item)
    {
        lock (_gate)
        {
            while (_items.Count >= _capacity) _items.Dequeue();
            _items.Enqueue(item);
        }
    }
    public IReadOnlyCollection<DeadLetterItem> GetAll()
    {
        lock (_gate) return _items.ToArray();
    }
}
