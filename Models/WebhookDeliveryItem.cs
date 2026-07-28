namespace GoIpSmsServer.Models;

public sealed record WebhookDeliveryItem(IncomingSms Sms, int Attempt = 1);

public sealed record DeadLetterItem(
    string EventId,
    string GatewayId,
    string MaskedSourceNumber,
    DateTimeOffset FailedAtUtc,
    int Attempts,
    int? HttpStatusCode,
    string Reason);
