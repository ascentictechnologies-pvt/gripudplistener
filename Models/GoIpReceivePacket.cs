namespace GoIpSmsServer.Models;

public sealed record GoIpReceivePacket(
    string ReceiveId,
    string GatewayId,
    string Password,
    string SourceNumber,
    string Message);

public sealed record GoIpKeepalivePacket(
    string Counter,
    string GatewayId,
    string Password,
    string? MobileNumber,
    int? SignalStrength,
    string? GsmStatus,
    string? VoipStatus,
    string? Imei,
    string? Imsi,
    string? Iccid);

public sealed record PacketParseResult<T>(T? Value, string? Error)
{
    public bool IsSuccess => Value is not null;
    public static PacketParseResult<T> Success(T value) => new(value, null);
    public static PacketParseResult<T> Failure(string error) => new(default, error);
}
