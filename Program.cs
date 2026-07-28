using System.Globalization;
using System.Text.Json;
using GoIpSmsServer.Configuration;
using GoIpSmsServer.Services;
using GoIpSmsServer.Utilities;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

var diagnosticsConfiguration = builder.Configuration
    .GetSection(DiagnosticsOptions.SectionName).Get<DiagnosticsOptions>() ?? new();
builder.WebHost.UseUrls(diagnosticsConfiguration.Enabled
    ? diagnosticsConfiguration.ListenUrl
    : "http://127.0.0.1:0");

builder.Services.AddWindowsService(options => options.ServiceName = "GoIP SMS Server");
builder.Services.AddSystemd();
builder.Services.AddOptions<GoIpOptions>().BindConfiguration(GoIpOptions.SectionName).ValidateOnStart();
builder.Services.AddOptions<WebhookOptions>().BindConfiguration(WebhookOptions.SectionName).ValidateOnStart();
builder.Services.AddOptions<DiagnosticsOptions>().BindConfiguration(DiagnosticsOptions.SectionName).ValidateOnStart();
builder.Services.AddOptions<ApplicationOptions>().BindConfiguration(ApplicationOptions.SectionName)
    .Validate(x => x.ShutdownGracePeriodSeconds is > 0 and <= 600,
        "Application:ShutdownGracePeriodSeconds must be between 1 and 600.").ValidateOnStart();
builder.Services.AddOptions<LoggingOptions>().BindConfiguration(LoggingOptions.SectionName);
builder.Services.AddSingleton<IValidateOptions<GoIpOptions>, GoIpOptionsValidator>();
builder.Services.AddSingleton<IValidateOptions<WebhookOptions>, WebhookOptionsValidator>();
builder.Services.AddSingleton<IValidateOptions<DiagnosticsOptions>, DiagnosticsOptionsValidator>();

var shutdownGracePeriod = builder.Configuration.GetValue<int?>("Application:ShutdownGracePeriodSeconds") ?? 30;
builder.Services.Configure<HostOptions>(options =>
    options.ShutdownTimeout = TimeSpan.FromSeconds(Math.Clamp(shutdownGracePeriod, 1, 600)));

builder.Services.AddSingleton<GoIpPacketParser>();
builder.Services.AddSingleton<GatewayAuthenticator>();
builder.Services.AddSingleton<IWebhookQueue, WebhookQueue>();
builder.Services.AddSingleton<GatewayStatusStore>();
builder.Services.AddSingleton<ServerMetrics>();
builder.Services.AddSingleton<DeadLetterStore>();
builder.Services.AddSingleton<WebhookSignatureService>();
builder.Services.AddSingleton<InMemoryDeduplicationService>();
builder.Services.AddSingleton<IDeduplicationService>(provider =>
    provider.GetRequiredService<InMemoryDeduplicationService>());
builder.Services.AddHostedService(provider => provider.GetRequiredService<InMemoryDeduplicationService>());

builder.Services.AddHttpClient(WebhookDispatcher.HttpClientName, (provider, client) =>
{
    var options = provider.GetRequiredService<IOptions<WebhookOptions>>().Value;
    client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("GoIpSmsServer/1.0");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

builder.Services.AddSingleton<WebhookDispatcher>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<WebhookDispatcher>());
builder.Services.AddSingleton<GoIpUdpListener>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<GoIpUdpListener>());

var app = builder.Build();
var diagnostics = app.Services.GetRequiredService<IOptions<DiagnosticsOptions>>().Value;

if (diagnostics.Enabled)
{
    app.Use(async (context, next) =>
    {
        var anonymousHealth = diagnostics.AllowAnonymousHealthCheck &&
                              context.Request.Path.Equals("/health", StringComparison.OrdinalIgnoreCase);
        var developmentWebhook = app.Environment.IsDevelopment() &&
                                 context.Request.Path.Equals("/test/incoming-sms", StringComparison.OrdinalIgnoreCase);
        if (!anonymousHealth && !developmentWebhook)
        {
            var supplied = context.Request.Headers["X-Diagnostics-Api-Key"].ToString();
            if (string.IsNullOrEmpty(supplied) || !SecureComparison.Equals(supplied, diagnostics.ApiKey))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { error = "Unauthorized" });
                return;
            }
        }
        await next(context);
    });

    app.MapGet("/health", (
        GoIpUdpListener listener,
        IWebhookQueue queue,
        GatewayStatusStore gateways) => Results.Ok(new
        {
            status = listener.IsRunning ? "Healthy" : "Unhealthy",
            udpListenerRunning = listener.IsRunning,
            queueCount = queue.Count,
            gatewayCount = gateways.Count,
            timestampUtc = DateTimeOffset.UtcNow
        }));

    app.MapGet("/api/status", (
        ServerMetrics metrics,
        IWebhookQueue queue,
        IDeduplicationService deduplication,
        DeadLetterStore deadLetters) => Results.Ok(new
        {
            applicationStartTimeUtc = metrics.StartedAtUtc,
            applicationUptime = DateTimeOffset.UtcNow - metrics.StartedAtUtc,
            queueCapacity = queue.Capacity,
            currentQueueCount = queue.Count,
            totalReceivedPackets = metrics.ReceivedPackets,
            totalAcceptedSms = metrics.AcceptedSms,
            totalDuplicateSms = metrics.DuplicateSms,
            totalInvalidPackets = metrics.InvalidPackets,
            totalAuthenticationFailures = metrics.AuthenticationFailures,
            totalSuccessfulWebhooks = metrics.SuccessfulWebhooks,
            totalFailedWebhooks = metrics.FailedWebhooks,
            currentDeadLetterCount = deadLetters.Count,
            currentDeduplicationCount = deduplication.Count
        }));

    app.MapGet("/api/gateways", (GatewayStatusStore store) => Results.Ok(store.GetAll()));
    app.MapGet("/api/dead-letters", (DeadLetterStore store) => Results.Ok(store.GetAll()));
}

if (app.Environment.IsDevelopment())
{
    app.MapPost("/test/incoming-sms", async (
        HttpRequest request,
        WebhookSignatureService signatures,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken) =>
    {
        using var reader = new StreamReader(request.Body);
        var rawJson = await reader.ReadToEndAsync(cancellationToken);
        if (!long.TryParse(request.Headers["X-GoIP-Timestamp"], NumberStyles.None, CultureInfo.InvariantCulture,
                out var timestamp))
            return Results.BadRequest(new { error = "Missing or invalid timestamp" });
        var sentAt = DateTimeOffset.FromUnixTimeSeconds(timestamp);
        if (DateTimeOffset.UtcNow - sentAt > TimeSpan.FromMinutes(5) ||
            sentAt - DateTimeOffset.UtcNow > TimeSpan.FromMinutes(1))
            return Results.BadRequest(new { error = "Timestamp is outside the accepted window" });
        var signature = request.Headers["X-GoIP-Signature"].ToString();
        if (string.IsNullOrEmpty(signature) || !signatures.Validate(signature, timestamp, rawJson))
            return Results.Json(new { error = "Invalid signature" }, statusCode: StatusCodes.Status401Unauthorized);
        try
        {
            using var document = JsonDocument.Parse(rawJson);
            var eventId = document.RootElement.GetProperty("eventId").GetString();
            var gatewayId = document.RootElement.GetProperty("gatewayId").GetString();
            var sourceNumber = document.RootElement.GetProperty("sourceNumber").GetString() ?? string.Empty;
            var messageLength = document.RootElement.GetProperty("message").GetString()?.Length ?? 0;
            loggerFactory.CreateLogger("DevelopmentWebhook").LogInformation(
                "Test webhook accepted {EventId} from {GatewayId}, number {SourceNumber}, length {MessageLength}",
                eventId, gatewayId, PhoneNumberNormalizer.Mask(sourceNumber), messageLength);
            return Results.Ok(new { accepted = true, eventId });
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { error = "Invalid JSON payload" });
        }
    });
}

app.Logger.LogInformation("Starting GoIP SMS Server");
await app.RunAsync();
