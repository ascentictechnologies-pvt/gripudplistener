namespace GoIpSmsServer.Models;

public sealed record GatewayStatus(
    string GatewayId,
    string GatewayIp,
    DateTimeOffset LastSeenUtc,
    string? MobileNumber,
    int? SignalStrength,
    string? GsmStatus,
    string? VoipStatus,
    string? Imei,
    string? Imsi,
    string? Iccid);
