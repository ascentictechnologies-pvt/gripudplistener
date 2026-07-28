using System.Text.RegularExpressions;

namespace GoIpSmsServer.Utilities;

public static partial class SensitiveDataRedactor
{
    [GeneratedRegex(@"(?i)(;(?:pass|password):)[^;]*")]
    private static partial Regex CredentialRegex();

    public static string RedactPacket(string packet) => CredentialRegex().Replace(packet, "$1[REDACTED]");

    public static string Truncate(string? value, int maximumLength = 512)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maximumLength ? value : value[..maximumLength] + "…";
    }
}
