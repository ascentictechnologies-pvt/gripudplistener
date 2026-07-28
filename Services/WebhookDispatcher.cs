using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using GoIpSmsServer.Configuration;
using GoIpSmsServer.Models;
using GoIpSmsServer.Utilities;
using Microsoft.Extensions.Options;

namespace GoIpSmsServer.Services;

public sealed class WebhookDispatcher : BackgroundService
{
    public const string HttpClientName = "GoIpWebhook";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<HttpStatusCode> RetryableStatuses =
    [
        HttpStatusCode.RequestTimeout,
        (HttpStatusCode)429,
        HttpStatusCode.InternalServerError,
        HttpStatusCode.BadGateway,
        HttpStatusCode.ServiceUnavailable,
        HttpStatusCode.GatewayTimeout
    ];

    private readonly IWebhookQueue _queue;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly WebhookSignatureService _signatureService;
    private readonly DeadLetterStore _deadLetters;
    private readonly ServerMetrics _metrics;
    private readonly WebhookOptions _options;
    private readonly ILogger<WebhookDispatcher> _logger;
    private int _activeDeliveries;

    public WebhookDispatcher(
        IWebhookQueue queue,
        IHttpClientFactory httpClientFactory,
        WebhookSignatureService signatureService,
        DeadLetterStore deadLetters,
        ServerMetrics metrics,
        IOptions<WebhookOptions> options,
        ILogger<WebhookDispatcher> logger)
    {
        _queue = queue;
        _httpClientFactory = httpClientFactory;
        _signatureService = signatureService;
        _deadLetters = deadLetters;
        _metrics = metrics;
        _options = options.Value;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var workers = Enumerable.Range(0, _options.WorkerCount)
            .Select(_ => ConsumeAsync(stoppingToken));
        return Task.WhenAll(workers);
    }

    private async Task ConsumeAsync(CancellationToken cancellationToken)
    {
        await foreach (var sms in _queue.ReadAllAsync(cancellationToken))
        {
            Interlocked.Increment(ref _activeDeliveries);
            try
            {
                await DeliverAsync(sms, cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _activeDeliveries);
            }
        }
    }

    public async Task<bool> DeliverAsync(IncomingSms sms, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(new
        {
            sms.EventId,
            sms.ReceiveId,
            sms.GatewayId,
            sms.SourceNumber,
            sms.Message,
            sms.GatewayIp,
            ReceivedAtUtc = sms.ReceivedAtUtc.UtcDateTime
        }, JsonOptions);
        int? finalStatus = null;
        string finalReason = "Unknown failure";
        var attemptsMade = 0;

        for (var attempt = 1; attempt <= _options.MaximumAttempts; attempt++)
        {
            attemptsMade = attempt;
            HttpResponseMessage? response = null;
            try
            {
                using var request = CreateRequest(sms.EventId, json, attempt);
                response = await _httpClientFactory.CreateClient(HttpClientName)
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                finalStatus = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    _metrics.WebhookSucceeded();
                    _logger.LogInformation("Webhook delivered for {EventId} on attempt {Attempt} with status {StatusCode}",
                        sms.EventId, attempt, finalStatus);
                    return true;
                }

                finalReason = await ReadLimitedResponseAsync(response, cancellationToken);
                if (!RetryableStatuses.Contains(response.StatusCode))
                    break;
                if (attempt < _options.MaximumAttempts)
                {
                    var delay = GetRetryDelay(response.Headers.RetryAfter, attempt);
                    _logger.LogWarning("Webhook retry for {EventId}, attempt {Attempt}, status {StatusCode}, delay {Delay}",
                        sms.EventId, attempt, finalStatus, delay);
                    await Task.Delay(delay, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                finalReason = "Webhook request timed out";
                if (attempt < _options.MaximumAttempts) await DelayForAttemptAsync(sms.EventId, attempt, cancellationToken);
            }
            catch (HttpRequestException exception)
            {
                finalReason = SensitiveDataRedactor.Truncate(exception.Message);
                if (attempt < _options.MaximumAttempts) await DelayForAttemptAsync(sms.EventId, attempt, cancellationToken);
            }
            finally
            {
                response?.Dispose();
            }
        }

        _metrics.WebhookFailed();
        var safeReason = SensitiveDataRedactor.Truncate(finalReason);
        _deadLetters.Add(new(sms.EventId, sms.GatewayId, PhoneNumberNormalizer.Mask(sms.SourceNumber),
            DateTimeOffset.UtcNow, attemptsMade, finalStatus, safeReason));
        _logger.LogError("Webhook permanently failed for {EventId}; status {StatusCode}; response {Response}",
            sms.EventId, finalStatus, safeReason);
        return false;
    }

    private HttpRequestMessage CreateRequest(string eventId, string json, int attempt)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var request = new HttpRequestMessage(HttpMethod.Post, _options.Url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("X-GoIP-Event-Id", eventId);
        request.Headers.TryAddWithoutValidation("X-GoIP-Timestamp", timestamp.ToString(CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("X-GoIP-Signature", _signatureService.CreateSignature(timestamp, json));
        request.Headers.TryAddWithoutValidation("X-GoIP-Delivery-Attempt", attempt.ToString(CultureInfo.InvariantCulture));
        request.Headers.UserAgent.ParseAdd("GoIpSmsServer/1.0");
        return request;
    }

    private async Task DelayForAttemptAsync(string eventId, int attempt, CancellationToken cancellationToken)
    {
        var delay = GetRetryDelay(null, attempt);
        _logger.LogWarning("Webhook network retry for {EventId}, attempt {Attempt}, delay {Delay}", eventId, attempt, delay);
        await Task.Delay(delay, cancellationToken);
    }

    private TimeSpan GetRetryDelay(RetryConditionHeaderValue? retryAfter, int attempt)
    {
        if (retryAfter?.Delta is { } delta) return Clamp(delta);
        if (retryAfter?.Date is { } date) return Clamp(date - DateTimeOffset.UtcNow);
        var exponential = _options.InitialRetryDelaySeconds * Math.Pow(2, attempt - 1);
        var capped = Math.Min(exponential, _options.MaximumRetryDelaySeconds);
        var jitter = capped == 0 ? 0 : Random.Shared.NextDouble() * Math.Min(1, capped * 0.2);
        return TimeSpan.FromSeconds(capped + jitter);
    }

    private TimeSpan Clamp(TimeSpan delay) =>
        TimeSpan.FromSeconds(Math.Clamp(delay.TotalSeconds, 0, _options.MaximumRetryDelaySeconds));

    private static async Task<string> ReadLimitedResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[512];
        var count = await stream.ReadAsync(buffer, cancellationToken);
        return Encoding.UTF8.GetString(buffer, 0, count);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        while ((_queue.Count > 0 || Volatile.Read(ref _activeDeliveries) > 0) &&
               !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }
        _logger.LogInformation(
            "Webhook dispatcher shutdown with {QueueCount} queued and {ActiveCount} active deliveries",
            _queue.Count, Volatile.Read(ref _activeDeliveries));
        await base.StopAsync(cancellationToken);
    }
}
