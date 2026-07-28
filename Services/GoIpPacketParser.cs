using System.Globalization;
using GoIpSmsServer.Configuration;
using GoIpSmsServer.Models;
using GoIpSmsServer.Utilities;
using Microsoft.Extensions.Options;

namespace GoIpSmsServer.Services;

public sealed class GoIpPacketParser(IOptions<GoIpOptions> options)
{
    private readonly GoIpOptions _options = options.Value;
    public PacketParseResult<GoIpReceivePacket> ParseReceive(string packet)
    {
        if (string.IsNullOrWhiteSpace(packet)) return PacketParseResult<GoIpReceivePacket>.Failure("Packet is empty.");
        if (!packet.StartsWith("RECEIVE:", StringComparison.Ordinal))
            return PacketParseResult<GoIpReceivePacket>.Failure("Invalid RECEIVE packet prefix.");

        var idMarker = packet.IndexOf(";id:", StringComparison.Ordinal);
        var passMarker = FindPasswordMarker(packet, idMarker, out var passwordMarkerLength);
        var sourceMarker = passMarker < 0 ? -1 : packet.IndexOf(";srcnum:", passMarker + passwordMarkerLength, StringComparison.Ordinal);
        var messageMarker = sourceMarker < 0 ? -1 : packet.IndexOf(";msg:", sourceMarker + 8, StringComparison.Ordinal);
        if (idMarker < 0) return PacketParseResult<GoIpReceivePacket>.Failure("Gateway ID marker is missing.");
        if (passMarker < 0) return PacketParseResult<GoIpReceivePacket>.Failure("Password marker is missing.");
        if (sourceMarker < 0) return PacketParseResult<GoIpReceivePacket>.Failure("Source number marker is missing.");
        if (messageMarker < 0) return PacketParseResult<GoIpReceivePacket>.Failure("Message marker is missing.");
        if (!(idMarker < passMarker && passMarker < sourceMarker && sourceMarker < messageMarker))
            return PacketParseResult<GoIpReceivePacket>.Failure("Packet markers are out of order.");

        var receiveId = packet[8..idMarker].Trim();
        var gatewayId = packet[(idMarker + 4)..passMarker].Trim();
        var password = packet[(passMarker + passwordMarkerLength)..sourceMarker];
        var source = packet[(sourceMarker + 8)..messageMarker].Trim();
        var message = packet[(messageMarker + 5)..];

        if (receiveId.Length is 0 or > 100 ||
            receiveId.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
            return PacketParseResult<GoIpReceivePacket>.Failure("Receive ID is invalid.");
        if (gatewayId.Length is 0 or > 100)
            return PacketParseResult<GoIpReceivePacket>.Failure("Gateway ID is invalid.");
        if (password.Length == 0) return PacketParseResult<GoIpReceivePacket>.Failure("Password is empty.");
        var normalizedSource = PhoneNumberNormalizer.Normalize(source);
        if (normalizedSource.Length is 0 or > 30)
            return PacketParseResult<GoIpReceivePacket>.Failure("Source number is invalid.");
        if (!_options.AllowEmptySms && message.Length == 0)
            return PacketParseResult<GoIpReceivePacket>.Failure("Empty SMS messages are disabled.");
        if (message.Length > _options.MaximumSmsLength)
            return PacketParseResult<GoIpReceivePacket>.Failure("SMS exceeds the configured maximum length.");

        return PacketParseResult<GoIpReceivePacket>.Success(
            new(receiveId, gatewayId, password, normalizedSource, message));
    }

    public PacketParseResult<GoIpKeepalivePacket> ParseKeepalive(string packet)
    {
        if (string.IsNullOrWhiteSpace(packet) || !packet.StartsWith("req:", StringComparison.OrdinalIgnoreCase))
            return PacketParseResult<GoIpKeepalivePacket>.Failure("Invalid keepalive packet prefix.");
        var fields = ParseFields(packet);
        if (!fields.TryGetValue("req", out var counter) || string.IsNullOrWhiteSpace(counter))
            return PacketParseResult<GoIpKeepalivePacket>.Failure("Keepalive counter is missing.");
        if (!fields.TryGetValue("id", out var id) || string.IsNullOrWhiteSpace(id))
            return PacketParseResult<GoIpKeepalivePacket>.Failure("Gateway ID is missing.");
        if ((!fields.TryGetValue("pass", out var password) && !fields.TryGetValue("password", out password)) ||
            string.IsNullOrEmpty(password))
            return PacketParseResult<GoIpKeepalivePacket>.Failure("Password is missing.");
        int? signal = fields.TryGetValue("signal", out var signalText) &&
                      int.TryParse(signalText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed : null;
        return PacketParseResult<GoIpKeepalivePacket>.Success(new(
            counter, id, password, Get("num"), signal, Get("gsm_status"), Get("voip_status"),
            Get("imei"), Get("imsi"), Get("iccid")));

        string? Get(string key) => fields.TryGetValue(key, out var value) ? value : null;
    }

    private static int FindPasswordMarker(string packet, int start, out int markerLength)
    {
        var pass = start < 0 ? -1 : packet.IndexOf(";pass:", start + 4, StringComparison.Ordinal);
        var password = start < 0 ? -1 : packet.IndexOf(";password:", start + 4, StringComparison.Ordinal);
        if (pass >= 0 && (password < 0 || pass < password))
        {
            markerLength = 6;
            return pass;
        }
        markerLength = 10;
        return password;
    }

    private static Dictionary<string, string> ParseFields(string packet)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in packet.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf(':');
            if (separator > 0) result[part[..separator].Trim()] = part[(separator + 1)..].Trim();
        }
        return result;
    }
}
