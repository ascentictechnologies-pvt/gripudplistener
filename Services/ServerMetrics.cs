namespace GoIpSmsServer.Services;

public sealed class ServerMetrics
{
    private long _receivedPackets, _acceptedSms, _duplicates, _invalidPackets, _authenticationFailures;
    private long _successfulWebhooks, _failedWebhooks;
    public DateTimeOffset StartedAtUtc { get; } = DateTimeOffset.UtcNow;
    public long ReceivedPackets => Interlocked.Read(ref _receivedPackets);
    public long AcceptedSms => Interlocked.Read(ref _acceptedSms);
    public long DuplicateSms => Interlocked.Read(ref _duplicates);
    public long InvalidPackets => Interlocked.Read(ref _invalidPackets);
    public long AuthenticationFailures => Interlocked.Read(ref _authenticationFailures);
    public long SuccessfulWebhooks => Interlocked.Read(ref _successfulWebhooks);
    public long FailedWebhooks => Interlocked.Read(ref _failedWebhooks);
    public void PacketReceived() => Interlocked.Increment(ref _receivedPackets);
    public void SmsAccepted() => Interlocked.Increment(ref _acceptedSms);
    public void Duplicate() => Interlocked.Increment(ref _duplicates);
    public void InvalidPacket() => Interlocked.Increment(ref _invalidPackets);
    public void AuthenticationFailed() => Interlocked.Increment(ref _authenticationFailures);
    public void WebhookSucceeded() => Interlocked.Increment(ref _successfulWebhooks);
    public void WebhookFailed() => Interlocked.Increment(ref _failedWebhooks);
}
