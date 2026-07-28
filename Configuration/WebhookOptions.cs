namespace GoIpSmsServer.Configuration;

public sealed class WebhookOptions
{
    public const string SectionName = "Webhook";
    public string Url { get; init; } = string.Empty;
    public string Secret { get; init; } = string.Empty;
    public bool RequireHttps { get; init; } = true;
    public int TimeoutSeconds { get; init; } = 15;
    public int MaximumAttempts { get; init; } = 5;
    public int InitialRetryDelaySeconds { get; init; } = 2;
    public int MaximumRetryDelaySeconds { get; init; } = 60;
    public int QueueCapacity { get; init; } = 10_000;
    public int WorkerCount { get; init; } = 2;
    public int DeadLetterCapacity { get; init; } = 1_000;
}

public sealed class DiagnosticsOptions
{
    public const string SectionName = "Diagnostics";
    public bool Enabled { get; init; }
    public string ListenUrl { get; init; } = "http://127.0.0.1:5055";
    public string ApiKey { get; init; } = string.Empty;
    public bool AllowAnonymousHealthCheck { get; init; } = true;
}

public sealed class ApplicationOptions
{
    public const string SectionName = "Application";
    public int ShutdownGracePeriodSeconds { get; init; } = 30;
}

public sealed class LoggingOptions
{
    public const string SectionName = "LoggingOptions";
    public bool LogSmsBodyAtDebugLevel { get; init; }
}
