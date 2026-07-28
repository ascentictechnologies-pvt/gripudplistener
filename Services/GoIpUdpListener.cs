using System.Net;
using System.Net.Sockets;
using System.Text;
using GoIpSmsServer.Configuration;
using GoIpSmsServer.Models;
using GoIpSmsServer.Utilities;
using Microsoft.Extensions.Options;

namespace GoIpSmsServer.Services;

public sealed class GoIpUdpListener : BackgroundService
{
    private readonly GoIpOptions _options;
    private readonly GoIpPacketParser _parser;
    private readonly GatewayAuthenticator _authenticator;
    private readonly IWebhookQueue _queue;
    private readonly IDeduplicationService _deduplication;
    private readonly GatewayStatusStore _gatewayStatuses;
    private readonly ServerMetrics _metrics;
    private readonly LoggingOptions _loggingOptions;
    private readonly ILogger<GoIpUdpListener> _logger;
    private UdpClient? _udpClient;
    private int _running;
    public bool IsRunning => Volatile.Read(ref _running) == 1;

    public GoIpUdpListener(
        IOptions<GoIpOptions> options,
        IOptions<LoggingOptions> loggingOptions,
        GoIpPacketParser parser,
        GatewayAuthenticator authenticator,
        IWebhookQueue queue,
        IDeduplicationService deduplication,
        GatewayStatusStore gatewayStatuses,
        ServerMetrics metrics,
        ILogger<GoIpUdpListener> logger)
    {
        _options = options.Value;
        _loggingOptions = loggingOptions.Value;
        _parser = parser;
        _authenticator = authenticator;
        _queue = queue;
        _deduplication = deduplication;
        _gatewayStatuses = gatewayStatuses;
        _metrics = metrics;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var endpoint = new IPEndPoint(IPAddress.Parse(_options.ListenAddress), _options.Port);
        _udpClient = new UdpClient(endpoint);
        Volatile.Write(ref _running, 1);
        _logger.LogInformation("GoIP UDP listener started on {Address}:{Port}", endpoint.Address, endpoint.Port);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                UdpReceiveResult received;
                try
                {
                    received = await _udpClient.ReceiveAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (SocketException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception, "Error receiving GoIP UDP packet");
                    continue;
                }
                await ProcessDatagramAsync(received, stoppingToken);
            }
        }
        finally
        {
            Volatile.Write(ref _running, 0);
            _logger.LogInformation("GoIP UDP listener stopped; {QueueCount} webhook messages remain queued", _queue.Count);
        }
    }

    public async Task ProcessDatagramAsync(UdpReceiveResult datagram, CancellationToken cancellationToken)
    {
        _metrics.PacketReceived();
        var remoteIp = datagram.RemoteEndPoint.Address.ToString();
        if (datagram.Buffer.Length > _options.MaximumPacketSizeBytes)
        {
            _metrics.InvalidPacket();
            _logger.LogWarning("Rejected oversized UDP packet of {PacketSize} bytes from {RemoteIp}", datagram.Buffer.Length, remoteIp);
            return;
        }

        string packet;
        try
        {
            packet = new UTF8Encoding(false, true).GetString(datagram.Buffer)
                .TrimStart('\0', '\r', '\n', ' ')
                .TrimEnd('\0');
        }
        catch (DecoderFallbackException)
        {
            _metrics.InvalidPacket();
            _logger.LogWarning("Rejected invalid UTF-8 UDP packet from {RemoteIp}", remoteIp);
            return;
        }

        try
        {
            if (packet.StartsWith("RECEIVE:", StringComparison.Ordinal))
                await ProcessReceiveAsync(packet, datagram.RemoteEndPoint, cancellationToken);
            else if (packet.StartsWith("req:", StringComparison.OrdinalIgnoreCase))
                await ProcessKeepaliveAsync(packet, datagram.RemoteEndPoint, cancellationToken);
            else
            {
                _metrics.InvalidPacket();
                _logger.LogWarning("Rejected unknown UDP packet type from {RemoteIp}", remoteIp);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to process UDP packet from {RemoteIp}", remoteIp);
        }
    }

    private async Task ProcessReceiveAsync(string packet, IPEndPoint remote, CancellationToken cancellationToken)
    {
        var parsed = _parser.ParseReceive(packet);
        if (!parsed.IsSuccess)
        {
            _metrics.InvalidPacket();
            _logger.LogWarning("Rejected invalid RECEIVE packet from {RemoteIp}: {Reason}", remote.Address, parsed.Error);
            return;
        }
        var value = parsed.Value!;
        var authentication = _authenticator.Authenticate(value.GatewayId, value.Password, remote.Address.ToString());
        if (!authentication.IsAuthenticated)
        {
            _metrics.AuthenticationFailed();
            if (authentication.Failure == AuthenticationFailure.SourceIpMismatch)
                _logger.LogWarning("Source IP mismatch for gateway {GatewayId} from {RemoteIp}", value.GatewayId, remote.Address);
            else
                _logger.LogWarning("Authentication failed for gateway {GatewayId} from {RemoteIp}", value.GatewayId, remote.Address);
            await SendAsync($"RECEIVE {value.ReceiveId} ERROR Authentication failed\n", remote, cancellationToken);
            return;
        }

        var eventId = $"{value.GatewayId}:{value.ReceiveId}";
        var now = DateTimeOffset.UtcNow;
        if (!_deduplication.TryReserve(eventId, now))
        {
            _metrics.Duplicate();
            _logger.LogInformation("Duplicate SMS {EventId} received for gateway {GatewayId} from {RemoteIp}",
                eventId, value.GatewayId, remote.Address);
            await SendAsync($"RECEIVE {value.ReceiveId} OK\n", remote, cancellationToken);
            return;
        }

        var sms = new IncomingSms(eventId, value.ReceiveId, value.GatewayId, value.SourceNumber, value.Message,
            remote.Address.ToString(), now);
        try
        {
            if (_queue.Count >= _queue.Capacity * 9 / 10)
                _logger.LogWarning("Webhook queue is near capacity: {QueueCount}/{QueueCapacity}", _queue.Count, _queue.Capacity);
            await _queue.EnqueueAsync(sms, cancellationToken);
        }
        catch
        {
            _deduplication.Remove(eventId);
            throw;
        }

        _metrics.SmsAccepted();
        _logger.LogInformation(
            "Accepted SMS {EventId} from gateway {GatewayId}, number {SourceNumber}, length {MessageLength}, IP {RemoteIp}",
            eventId, value.GatewayId, PhoneNumberNormalizer.Mask(value.SourceNumber), value.Message.Length, remote.Address);
        if (_loggingOptions.LogSmsBodyAtDebugLevel)
            _logger.LogDebug("SMS body for {EventId}: {Message}", eventId, value.Message);
        await SendAsync($"RECEIVE {value.ReceiveId} OK\n", remote, cancellationToken);
    }

    private async Task ProcessKeepaliveAsync(string packet, IPEndPoint remote, CancellationToken cancellationToken)
    {
        var parsed = _parser.ParseKeepalive(packet);
        if (!parsed.IsSuccess)
        {
            _metrics.InvalidPacket();
            _logger.LogWarning("Rejected invalid keepalive from {RemoteIp}: {Reason}", remote.Address, parsed.Error);
            return;
        }
        var value = parsed.Value!;
        var authentication = _authenticator.Authenticate(value.GatewayId, value.Password, remote.Address.ToString());
        if (!authentication.IsAuthenticated)
        {
            _metrics.AuthenticationFailed();
            if (authentication.Failure == AuthenticationFailure.IncorrectPassword)
            {
                _logger.LogWarning(
                    "Keepalive authentication failed for gateway {GatewayId} from {RemoteIp}: {Failure}. " +
                    "Configured password length: {ConfiguredPasswordLength}; received password length: {ReceivedPasswordLength} {MaskedPassword}",
                    value.GatewayId,
                    remote.Address,
                    authentication.Failure,
                    authentication.Gateway!.Password.Length,
                    value.Password.Length,
                    value.Password);
            }
            else
            {
                _logger.LogWarning(
                    "Keepalive authentication failed for gateway {GatewayId} from {RemoteIp}: {Failure} {MaskedPassword}",
                    value.GatewayId, remote.Address, authentication.Failure, PhoneNumberNormalizer.Mask(value.Password));
            }
            return;
        }
        _gatewayStatuses.Update(new(value.GatewayId, remote.Address.ToString(), DateTimeOffset.UtcNow,
            value.MobileNumber, value.SignalStrength, value.GsmStatus, value.VoipStatus,
            value.Imei, value.Imsi, value.Iccid));
        _logger.LogInformation("Gateway {GatewayId} keepalive received from {RemoteIp}", value.GatewayId, remote.Address);
        await SendAsync($"reg:{value.Counter};status:0;\n", remote, cancellationToken);
    }

    private async Task SendAsync(string response, IPEndPoint remote, CancellationToken cancellationToken)
    {
        var client = _udpClient;
        if (client is null) return;
        var bytes = Encoding.UTF8.GetBytes(response);
        await client.SendAsync(bytes, remote, cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        Volatile.Write(ref _running, 0);
        _udpClient?.Dispose();
        _queue.Complete();
        await base.StopAsync(cancellationToken);
        _logger.LogInformation("Graceful UDP shutdown complete");
    }

    public override void Dispose()
    {
        _udpClient?.Dispose();
        base.Dispose();
    }
}
