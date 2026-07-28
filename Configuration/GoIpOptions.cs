namespace GoIpSmsServer.Configuration;

public sealed class GoIpOptions
{
    public const string SectionName = "GoIp";
    public string ListenAddress { get; init; } = "0.0.0.0";
    public int Port { get; init; } = 44444;
    public int MaximumPacketSizeBytes { get; init; } = 65_535;
    public int MaximumSmsLength { get; init; } = 10_000;
    public bool AllowEmptySms { get; init; }
    public int DeduplicationRetentionMinutes { get; init; } = 1_440;
    public int DeduplicationCleanupIntervalMinutes { get; init; } = 10;
    public int MaximumDeduplicationEntries { get; init; } = 100_000;
    public IReadOnlyList<GatewayOptions> Gateways { get; init; } = [];
}

public sealed class GatewayOptions
{
    public string Id { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string? AllowedIpAddress { get; init; }
}
