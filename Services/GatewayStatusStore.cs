using System.Collections.Concurrent;
using GoIpSmsServer.Models;

namespace GoIpSmsServer.Services;

public sealed class GatewayStatusStore
{
    private readonly ConcurrentDictionary<string, GatewayStatus> _statuses = new(StringComparer.Ordinal);
    public int Count => _statuses.Count;
    public IReadOnlyCollection<GatewayStatus> GetAll() => _statuses.Values.OrderBy(x => x.GatewayId).ToArray();
    public void Update(GatewayStatus status) => _statuses[status.GatewayId] = status;
}
