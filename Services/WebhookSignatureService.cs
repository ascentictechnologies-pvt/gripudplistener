using System.Security.Cryptography;
using System.Text;
using GoIpSmsServer.Configuration;
using GoIpSmsServer.Utilities;
using Microsoft.Extensions.Options;

namespace GoIpSmsServer.Services;

public sealed class WebhookSignatureService
{
    private readonly byte[] _secret;
    public WebhookSignatureService(IOptions<WebhookOptions> options) =>
        _secret = Encoding.UTF8.GetBytes(options.Value.Secret);

    public string CreateSignature(long unixTimestamp, string rawJson)
    {
        var payload = Encoding.UTF8.GetBytes($"{unixTimestamp}.{rawJson}");
        var hash = HMACSHA256.HashData(_secret, payload);
        return $"sha256={Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    public bool Validate(string signature, long unixTimestamp, string rawJson) =>
        SecureComparison.Equals(signature, CreateSignature(unixTimestamp, rawJson));
}
