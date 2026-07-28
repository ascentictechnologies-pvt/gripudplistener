using System.Net;
using Microsoft.Extensions.Options;

namespace GoIpSmsServer.Configuration;

public sealed class GoIpOptionsValidator : IValidateOptions<GoIpOptions>
{
    public ValidateOptionsResult Validate(string? name, GoIpOptions options)
    {
        var errors = new List<string>();
        if (!IPAddress.TryParse(options.ListenAddress, out _)) errors.Add("GoIp:ListenAddress must be a valid IP address.");
        if (options.Port is < 1 or > 65_535) errors.Add("GoIp:Port must be between 1 and 65535.");
        if (options.MaximumPacketSizeBytes is < 1 or > 65_535) errors.Add("GoIp:MaximumPacketSizeBytes must be between 1 and 65535.");
        if (options.MaximumSmsLength < 0) errors.Add("GoIp:MaximumSmsLength cannot be negative.");
        if (options.DeduplicationRetentionMinutes < 1 || options.DeduplicationCleanupIntervalMinutes < 1)
            errors.Add("Deduplication retention and cleanup intervals must be positive.");
        if (options.MaximumDeduplicationEntries < 1) errors.Add("GoIp:MaximumDeduplicationEntries must be positive.");
        if (options.Gateways.Count == 0) errors.Add("At least one GoIP gateway must be configured.");

        foreach (var gateway in options.Gateways)
        {
            if (string.IsNullOrWhiteSpace(gateway.Id)) errors.Add("Gateway ID cannot be empty.");
            if (gateway.Id.Length > 100) errors.Add($"Gateway ID '{gateway.Id}' exceeds 100 characters.");
            if (string.IsNullOrWhiteSpace(gateway.Password)) errors.Add($"Password for gateway '{gateway.Id}' cannot be empty.");
            if (!string.IsNullOrWhiteSpace(gateway.AllowedIpAddress) &&
                !IPAddress.TryParse(gateway.AllowedIpAddress, out _))
                errors.Add($"AllowedIpAddress for gateway '{gateway.Id}' is invalid.");
        }

        if (options.Gateways.GroupBy(g => g.Id, StringComparer.Ordinal).Any(g => g.Count() > 1))
            errors.Add("Duplicate gateway IDs are not allowed.");
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

public sealed class WebhookOptionsValidator : IValidateOptions<WebhookOptions>
{
    public ValidateOptionsResult Validate(string? name, WebhookOptions options)
    {
        var errors = new List<string>();
        if (!Uri.TryCreate(options.Url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            errors.Add("Webhook:Url must be an absolute HTTP or HTTPS URL.");
        else if (options.RequireHttps && uri.Scheme != Uri.UriSchemeHttps)
            errors.Add("Webhook:Url must use HTTPS when RequireHttps is enabled.");
        if (string.IsNullOrWhiteSpace(options.Secret)) errors.Add("Webhook:Secret cannot be empty.");
        if (options.TimeoutSeconds < 1 || options.MaximumAttempts < 1 ||
            options.InitialRetryDelaySeconds < 0 || options.MaximumRetryDelaySeconds < 1)
            errors.Add("Webhook timeout, attempts, and retry settings are invalid.");
        if (options.QueueCapacity < 1 || options.WorkerCount < 1 || options.DeadLetterCapacity < 1)
            errors.Add("Webhook queue, worker, and dead-letter capacities must be positive.");
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

public sealed class DiagnosticsOptionsValidator : IValidateOptions<DiagnosticsOptions>
{
    public ValidateOptionsResult Validate(string? name, DiagnosticsOptions options)
    {
        if (!options.Enabled) return ValidateOptionsResult.Success;
        if (!Uri.TryCreate(options.ListenUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return ValidateOptionsResult.Fail("Diagnostics:ListenUrl must be a valid HTTP or HTTPS URL.");
        return string.IsNullOrWhiteSpace(options.ApiKey)
            ? ValidateOptionsResult.Fail("Diagnostics:ApiKey cannot be empty when diagnostics are enabled.")
            : ValidateOptionsResult.Success;
    }
}
