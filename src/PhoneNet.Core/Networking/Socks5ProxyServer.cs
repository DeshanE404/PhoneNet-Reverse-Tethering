using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PhoneNet.Core.Networking;

public sealed record Socks5ProxyEvent(string Message, string? ClientEndpoint = null, string? Destination = null, long BytesFromClient = 0, long BytesToClient = 0);

public sealed class Socks5ProxyServer : IAsyncDisposable
{
    public const int DefaultPort = 27184;
    private const byte Version = 5, NoAuthentication = 0, NoAcceptableMethods = 255, ConnectCommand = 1;
    private const byte Succeeded = 0, GeneralFailure = 1, NetworkUnreachable = 3, HostUnreachable = 4;
    private const byte ConnectionRefused = 5, CommandNotSupported = 7, AddressTypeNotSupported = 8;
    private const byte IPv4 = 1, DomainName = 3, IPv6 = 4;
    private readonly int configuredPort;
    private readonly TimeSpan handshakeTimeout, connectTimeout;
    private readonly object stateLock = new();
    private readonly ConcurrentDictionary<TcpClient, byte> clients = new();
    private ConcurrentBag<Task> clientTasks = new();
    private TcpListener? listener;
    private CancellationTokenSource? cancellation;
    private Task? acceptTask;

    public Socks5ProxyServer(int port = DefaultPort, TimeSpan? handshakeTimeout = null, TimeSpan? connectTimeout = null)
    {
        if (port is < 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        configuredPort = port;
        this.handshakeTimeout = handshakeTimeout ?? TimeSpan.FromSeconds(10);
        this.connectTimeout = connectTimeout ?? TimeSpan.FromSeconds(10);
        if (this.handshakeTimeout <= TimeSpan.Zero || this.connectTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(handshakeTimeout));
    }

    public event Action<Socks5ProxyEvent>? EventReported;
    public bool IsRunning { get; private set; }
    public int Port { get; private set; } = DefaultPort;
    public IPAddress ListenAddress => IPAddress.Loopback;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (stateLock)
        {
            if (IsRunning) return Task.CompletedTask;
            var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var newListener = new TcpListener(IPAddress.Loopback, configuredPort);
            try
            {
                newListener.Start();
                listener = newListener;
                cancellation = linked;
                clientTasks = new ConcurrentBag<Task>();
                Port = ((IPEndPoint)newListener.LocalEndpoint).Port;
                IsRunning = true;
                acceptTask = AcceptClientsAsync(newListener, linked.Token);
                Report($"SOCKS5 proxy started on 127.0.0.1:{Port}");
                return Task.CompletedTask;
            }
            catch
            {
                newListener.Stop();
                linked.Dispose();
                throw;
            }
        }
    }

    public async Task StopAsync()
    {
        TcpListener? currentListener;
        CancellationTokenSource? currentCancellation;
        Task? currentAcceptTask;
        lock (stateLock)
        {
            if (!IsRunning) return;
            IsRunning = false;
            currentListener = listener;
            currentCancellation = cancellation;
            currentAcceptTask = acceptTask;
            listener = null;
            cancellation = null;
            acceptTask = null;
        }

        currentCancellation!.Cancel();
        currentListener!.Stop();
        foreach (var client in clients.Keys)
            try { client.Close(); } catch (ObjectDisposedException) { }
        try { await currentAcceptTask!; } catch (OperationCanceledException) { } catch (ObjectDisposedException) { }
        try { await Task.WhenAll(clientTasks.ToArray()); } catch (OperationCanceledException) { } catch (IOException) { } catch (SocketException) { }
        currentCancellation.Dispose();
        Report("SOCKS5 proxy stopped.");
    }

    private async Task AcceptClientsAsync(TcpListener currentListener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await currentListener.AcceptTcpClientAsync(token);
                clients[client] = 0;
                var task = HandleClientAsync(client, token);
                clientTasks.Add(task);
                _ = task;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (ObjectDisposedException) when (token.IsCancellationRequested) { }
            catch (SocketException) when (token.IsCancellationRequested) { }
            catch (SocketException exception) { Report($"SOCKS5 accept failed: {exception.SocketErrorCode}."); client?.Close(); }
        }
    }


private async Task HandleClientAsync(TcpClient client, CancellationToken serverToken)
    {
        var endpoint = client.Client.RemoteEndPoint?.ToString();
        Report("SOCKS5 client connected.", endpoint);
        try
        {
            using (client)
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(serverToken))
            {
                timeout.CancelAfter(handshakeTimeout);
                var destination = await NegotiateAndConnectAsync(client, timeout.Token, endpoint);
                if (destination is null) return;
                using (destination) await ForwardAsync(client, destination, serverToken, endpoint, destination.Destination);
            }
        }
        catch (OperationCanceledException) when (serverToken.IsCancellationRequested) { }
        catch (OperationCanceledException) { Report("SOCKS5 client handshake or connection timed out.", endpoint); }
        catch (IOException) { Report("SOCKS5 client disconnected.", endpoint); }
        catch (SocketException exception) { Report($"SOCKS5 client socket failed: {exception.SocketErrorCode}.", endpoint); }
        catch (Exception exception) { Report($"SOCKS5 client failed: {exception.GetType().Name}.", endpoint); }
        finally { clients.TryRemove(client, out _); Report("SOCKS5 client connection closed.", endpoint); }
    }

    private async Task<ConnectedDestination?> NegotiateAndConnectAsync(TcpClient client, CancellationToken token, string? endpoint)
    {
        var stream = client.GetStream();
        var greeting = new byte[2];
        if (!await ReadExactlyAsync(stream, greeting, token)) return null;
        var methods = new byte[greeting[1]];
        if (!await ReadExactlyAsync(stream, methods, token)) return null;
        if (greeting[0] != Version || !methods.Contains(NoAuthentication))
        {
            await TryWriteAsync(stream, new byte[] { Version, NoAcceptableMethods }, token);
            Report(greeting[0] == Version ? "SOCKS5 client offered no supported authentication method." : "SOCKS5 client used an unsupported protocol version.", endpoint);
            return null;
        }

        await stream.WriteAsync(new byte[] { Version, NoAuthentication }, token);
        var header = new byte[4];
        if (!await ReadExactlyAsync(stream, header, token)) return null;
        if (header[0] != Version || header[2] != 0)
        {
            await SendReplyAsync(stream, GeneralFailure, null, token);
            return null;
        }
        if (header[1] != ConnectCommand)
        {
            await SendReplyAsync(stream, CommandNotSupported, null, token);
            Report("SOCKS5 command not supported.", endpoint);
            return null;
        }

        var request = await ReadRequestAsync(stream, header[3], token);
        if (request is null)
        {
            await SendReplyAsync(stream, AddressTypeNotSupported, null, token);
            return null;
        }

        var destinationText = $"{request.Host}:{request.Port}";
        Report("SOCKS5 destination requested.", endpoint, destinationText);
        var connection = await ConnectDestinationAsync(request, token);
        if (connection.Client is null)
        {
            await SendReplyAsync(stream, connection.ReplyCode, null, token);
            Report($"SOCKS5 destination connection failed ({connection.ReplyCode}).", endpoint, destinationText);
            return null;
        }

        var localEndpoint = connection.Client.Client.LocalEndPoint as IPEndPoint;
        await SendReplyAsync(stream, Succeeded, localEndpoint, token);
        Report("SOCKS5 destination connected.", endpoint, destinationText);
        return new ConnectedDestination(connection.Client, destinationText);
    }

    private async Task<(TcpClient? Client, byte ReplyCode)> ConnectDestinationAsync(Socks5Request request, CancellationToken token)
    {
        IPAddress[] addresses;
        try
        {
            addresses = IPAddress.TryParse(request.Host, out var parsedAddress)
                ? [parsedAddress]
                : await Dns.GetHostAddressesAsync(request.Host);
        }
        catch (SocketException exception) { return (null, MapSocketError(exception.SocketErrorCode)); }
        catch (ArgumentException) { return (null, HostUnreachable); }

        byte replyCode = HostUnreachable;
        foreach (var address in addresses.Where(address => address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
        {
            var destination = new TcpClient(address.AddressFamily);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(connectTimeout);
            try
            {
                await destination.ConnectAsync(address, request.Port, timeout.Token);
                return (destination, Succeeded);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { replyCode = HostUnreachable; destination.Dispose(); }
            catch (SocketException exception) { replyCode = MapSocketError(exception.SocketErrorCode); destination.Dispose(); }
        }

        return (null, replyCode);
    }


    private static async Task<Socks5Request?> ReadRequestAsync(Stream stream, byte addressType, CancellationToken token)
    {
        string? host;
        switch (addressType)
        {
            case IPv4:
                var ipv4 = new byte[4];
                if (!await ReadExactlyAsync(stream, ipv4, token)) return null;
                host = new IPAddress(ipv4).ToString();
                break;
            case DomainName:
                var length = new byte[1];
                if (!await ReadExactlyAsync(stream, length, token) || length[0] == 0) return null;
                var domain = new byte[length[0]];
                if (!await ReadExactlyAsync(stream, domain, token)) return null;
                host = Encoding.ASCII.GetString(domain);
                if (host.Any(character => character == '\0' || char.IsControl(character))) return null;
                break;
            case IPv6:
                var ipv6 = new byte[16];
                if (!await ReadExactlyAsync(stream, ipv6, token)) return null;
                host = new IPAddress(ipv6).ToString();
                break;
            default:
                return null;
        }

        var portBytes = new byte[2];
        if (!await ReadExactlyAsync(stream, portBytes, token)) return null;
        var port = BinaryPrimitives.ReadUInt16BigEndian(portBytes);
        return port == 0 ? null : new Socks5Request(host, port);
    }

    private async Task ForwardAsync(TcpClient client, ConnectedDestination destination, CancellationToken serverToken, string? endpoint, string destinationText)
    {
        var clientStream = client.GetStream();
        var destinationStream = destination.Client.GetStream();
        using var forwardingCancellation = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
        var clientToDestination = CopyAsync(clientStream, destinationStream, forwardingCancellation.Token, destination.Client);
        var destinationToClient = CopyAsync(destinationStream, clientStream, forwardingCancellation.Token, client);
        try { await Task.WhenAll(clientToDestination, destinationToClient); }
        catch (OperationCanceledException) when (serverToken.IsCancellationRequested) { }
        finally
        {
            forwardingCancellation.Cancel();
            Report("SOCKS5 forwarding ended.", endpoint, destinationText, GetCompletedBytes(clientToDestination), GetCompletedBytes(destinationToClient));
        }
    }

    private static async Task<long> CopyAsync(Stream source, Stream destination, CancellationToken token, TcpClient destinationClient)
    {
        var buffer = new byte[16 * 1024];
        long total = 0;
        try
        {
            while (true)
            {
                var count = await source.ReadAsync(buffer, token);
                if (count == 0)
                {
                    TryShutdownSend(destinationClient);
                    return total;
                }
                await destination.WriteAsync(buffer.AsMemory(0, count), token);
                total += count;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return total; }
        catch (IOException) { return total; }
        catch (SocketException) { return total; }
    }

    private static long GetCompletedBytes(Task<long> task) => task.IsCompletedSuccessfully ? task.Result : 0;


    private static void TryShutdownSend(TcpClient client)
    {
        try { client.Client.Shutdown(SocketShutdown.Send); }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
    }

    private static byte MapSocketError(SocketError error) => error switch
    {
        SocketError.ConnectionRefused => ConnectionRefused,
        SocketError.NetworkUnreachable => NetworkUnreachable,
        SocketError.HostUnreachable => HostUnreachable,
        SocketError.TimedOut => HostUnreachable,
        SocketError.AddressNotAvailable => NetworkUnreachable,
        _ => GeneralFailure
    };

    private static async Task<bool> ReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken token)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer[offset..], token);
            if (count == 0) return false;
            offset += count;
        }
        return true;
    }

    private static async Task TryWriteAsync(Stream stream, ReadOnlyMemory<byte> data, CancellationToken token)
    {
        try { await stream.WriteAsync(data, token); }
        catch (IOException) { }
        catch (OperationCanceledException) { }
    }

    private static async Task SendReplyAsync(Stream stream, byte replyCode, IPEndPoint? endpoint, CancellationToken token)
    {
        endpoint ??= new IPEndPoint(IPAddress.Any, 0);
        var address = endpoint.Address.GetAddressBytes();
        var addressType = endpoint.AddressFamily == AddressFamily.InterNetworkV6 ? IPv6 : IPv4;
        if (addressType == IPv4 && address.Length != 4) address = IPAddress.Any.GetAddressBytes();
        if (addressType == IPv6 && address.Length != 16) address = IPAddress.IPv6Any.GetAddressBytes();
        var response = new byte[4 + address.Length + 2];
        response[0] = Version;
        response[1] = replyCode;
        response[3] = addressType;
        address.CopyTo(response, 4);
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(4 + address.Length), (ushort)endpoint.Port);
        await stream.WriteAsync(response, token);
    }

    private void Report(string message, string? endpoint = null, string? destination = null, long bytesFromClient = 0, long bytesToClient = 0)
    {
        try { EventReported?.Invoke(new Socks5ProxyEvent(message, endpoint, destination, bytesFromClient, bytesToClient)); }
        catch { }
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private sealed record Socks5Request(string Host, int Port);
    private sealed record ConnectedDestination(TcpClient Client, string Destination) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

}

