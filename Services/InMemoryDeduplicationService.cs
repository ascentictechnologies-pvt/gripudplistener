using System.Collections.Concurrent;
using GoIpSmsServer.Configuration;
using Microsoft.Extensions.Options;

namespace GoIpSmsServer.Services;

public sealed class InMemoryDeduplicationService : BackgroundService, IDeduplicationService
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _entries = new(StringComparer.Ordinal);
    private readonly TimeSpan _retention;
    private readonly TimeSpan _cleanupInterval;
    private readonly int _maximumEntries;
    private readonly ILogger<InMemoryDeduplicationService> _logger;
    public int Count => _entries.Count;

    public InMemoryDeduplicationService(IOptions<GoIpOptions> options, ILogger<InMemoryDeduplicationService> logger)
    {
        _retention = TimeSpan.FromMinutes(options.Value.DeduplicationRetentionMinutes);
        _cleanupInterval = TimeSpan.FromMinutes(options.Value.DeduplicationCleanupIntervalMinutes);
        _maximumEntries = options.Value.MaximumDeduplicationEntries;
        _logger = logger;
    }

    public bool TryReserve(string eventId, DateTimeOffset now)
    {
        while (true)
        {
            if (_entries.TryGetValue(eventId, out var existing))
            {
                if (now - existing <= _retention) return false;
                if (_entries.TryUpdate(eventId, now, existing)) return true;
                continue;
            }
            if (_entries.Count >= _maximumEntries)
            {
                Cleanup(now);
                if (_entries.Count >= _maximumEntries)
                {
                    var oldest = _entries.MinBy(entry => entry.Value);
                    _entries.TryRemove(oldest.Key, out _);
                }
            }
            return _entries.TryAdd(eventId, now);
        }
    }

    public bool Remove(string eventId) => _entries.TryRemove(eventId, out _);

    public int Cleanup(DateTimeOffset now)
    {
        var removed = 0;
        foreach (var entry in _entries)
            if (now - entry.Value > _retention && _entries.TryRemove(entry.Key, out _)) removed++;
        return removed;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_cleanupInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var removed = Cleanup(DateTimeOffset.UtcNow);
            if (removed > 0) _logger.LogInformation("Removed {Count} expired deduplication keys", removed);
        }
    }
}
