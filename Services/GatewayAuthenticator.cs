using GoIpSmsServer.Configuration;
using GoIpSmsServer.Utilities;
using Microsoft.Extensions.Options;

namespace GoIpSmsServer.Services;

public enum AuthenticationFailure { None, UnknownGateway, IncorrectPassword, SourceIpMismatch }

public sealed record AuthenticationResult(bool IsAuthenticated, GatewayOptions? Gateway, AuthenticationFailure Failure);

public sealed class GatewayAuthenticator
{
    private readonly IReadOnlyDictionary<string, GatewayOptions> _gateways;

    public GatewayAuthenticator(IOptions<GoIpOptions> options) =>
        _gateways = options.Value.Gateways.ToDictionary(x => x.Id, StringComparer.Ordinal);

    public AuthenticationResult Authenticate(string gatewayId, string password, string remoteIp)
    {
        if (!_gateways.TryGetValue(gatewayId, out var gateway))
            return new(false, null, AuthenticationFailure.UnknownGateway);
        if (!SecureComparison.Equals(gateway.Password, password))
            return new(false, gateway, AuthenticationFailure.IncorrectPassword);
        if (!string.IsNullOrWhiteSpace(gateway.AllowedIpAddress) &&
            !string.Equals(gateway.AllowedIpAddress, remoteIp, StringComparison.OrdinalIgnoreCase))
            return new(false, gateway, AuthenticationFailure.SourceIpMismatch);
        return new(true, gateway, AuthenticationFailure.None);
    }
}
