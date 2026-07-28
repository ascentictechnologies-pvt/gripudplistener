namespace GoIpSmsServer.Models;

public sealed record IncomingSms(
    string EventId,
    string ReceiveId,
    string GatewayId,
    string SourceNumber,
    string Message,
    string GatewayIp,
    DateTimeOffset ReceivedAtUtc);
