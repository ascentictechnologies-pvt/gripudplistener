namespace GoIpSmsServer.Services;

public interface IDeduplicationService
{
    int Count { get; }
    bool TryReserve(string eventId, DateTimeOffset now);
    bool Remove(string eventId);
    int Cleanup(DateTimeOffset now);
}
