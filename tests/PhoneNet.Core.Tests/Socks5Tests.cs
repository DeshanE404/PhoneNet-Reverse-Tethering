using System.Net;
using System.Net.Sockets;
using System.Text;
using PhoneNet.Core.Networking;

internal static class Socks5Tests
{
    public static async Task RunAsync()
    {
        await using var echo = await EchoServer.StartAsync(IPAddress.Loopback);
        await using var proxy = new Socks5ProxyServer(0, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(2));
        await proxy.StartAsync();
        Assert(proxy.ListenAddress.Equals(IPAddress.Loopback) && proxy.Port != 27183, "loopback SOCKS5 listener");

        using (var client = await OpenAsync(proxy.Port, "127.0.0.1", echo.Port, 1))
        {
            await SendAndExpectAsync(client, "ipv4");
        }

        using (var client = await OpenAsync(proxy.Port, "localhost", echo.Port, 3))
        {
            await SendAndExpectAsync(client, "domain");
        }

        if (await EchoServer.TryStartAsync(IPAddress.IPv6Loopback) is { } ipv6Echo)
        {
            await using (ipv6Echo)
            using (var client = await OpenAsync(proxy.Port, "::1", ipv6Echo.Port, 4))
            {
                await SendAndExpectAsync(client, "ipv6");
            }
        }

        Assert(await GetNegotiationCodeAsync(proxy.Port, [4, 1, 0]) == 255, "invalid protocol version");
        Assert(await GetNegotiationCodeAsync(proxy.Port, [5, 1, 2]) == 255, "unsupported authentication method");
        Assert(await GetRequestCodeAsync(proxy.Port, 2, "127.0.0.1", echo.Port, 1) == 7, "unsupported command");

        int unusedPort;
        await using (var unused = await ReservePortAsync())
        {
            unusedPort = unused.Port;
        }
        var unreachableCode = await GetRequestCodeAsync(proxy.Port, 1, "127.0.0.1", unusedPort, 1);
        Assert(unreachableCode != 0, "unreachable destination");

        var clients = await Task.WhenAll(Enumerable.Range(0, 4).Select(async index =>
        {
            using var client = await OpenAsync(proxy.Port, "127.0.0.1", echo.Port, 1);
            await SendAndExpectAsync(client, $"client-{index}");
            return true;
        }));
        Assert(clients.All(value => value), "multiple simultaneous clients");

        using var hangingClient = new TcpClient();
        await hangingClient.ConnectAsync(IPAddress.Loopback, proxy.Port);
        var stopTask = proxy.StopAsync();
        await stopTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert(!proxy.IsRunning, "cancellation and graceful shutdown");
        Console.WriteLine("SOCKS5 handshake, commands, forwarding, concurrency, failure, and shutdown checks passed.");
    }

    private static async Task<TcpClient> OpenAsync(int proxyPort, string host, int destinationPort, byte addressType)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxyPort);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 0 });
        var greeting = await ReadExactAsync(stream, 2);
        Assert(greeting.SequenceEqual(new byte[] { 5, 0 }), "no-authentication negotiation");

        var request = new List<byte> { 5, 1, 0, addressType };
        if (addressType == 1)
        {
            request.AddRange(IPAddress.Parse(host).GetAddressBytes());
        }
        else if (addressType == 3)
        {
            var domain = Encoding.ASCII.GetBytes(host);
            request.Add((byte)domain.Length);
            request.AddRange(domain);
        }
        else
        {
            request.AddRange(IPAddress.Parse(host).GetAddressBytes());
        }
        request.Add((byte)(destinationPort >> 8));
        request.Add((byte)destinationPort);
        await stream.WriteAsync(request.ToArray());
        var response = await ReadResponseAsync(stream);
        Assert(response[1] == 0, $"CONNECT succeeded for {host}");
        return client;
    }

    private static async Task SendAndExpectAsync(TcpClient client, string value)
    {
        var payload = Encoding.UTF8.GetBytes(value);
        var stream = client.GetStream();
        await stream.WriteAsync(payload);
        var received = await ReadExactAsync(stream, payload.Length);
        Assert(received.SequenceEqual(payload), "bidirectional data forwarding");
    }

    private static async Task<byte> GetNegotiationCodeAsync(int proxyPort, byte[] greeting)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxyPort);
        var stream = client.GetStream();
        await stream.WriteAsync(greeting);
        return (await ReadExactAsync(stream, 2))[1];
    }

    private static async Task<byte> GetRequestCodeAsync(int proxyPort, byte command, string host, int destinationPort, byte addressType)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxyPort);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 0 });
        Assert((await ReadExactAsync(stream, 2))[1] == 0, "request test negotiation");
        var request = new List<byte> { 5, command, 0, addressType };
        request.AddRange(addressType == 3 ? new[] { (byte)host.Length }.Concat(Encoding.ASCII.GetBytes(host)) : IPAddress.Parse(host).GetAddressBytes());
        request.Add((byte)(destinationPort >> 8));
        request.Add((byte)destinationPort);
        await stream.WriteAsync(request.ToArray());
        return (await ReadExactAsync(stream, 2))[1];
    }

    private static async Task<byte[]> ReadResponseAsync(NetworkStream stream)
    {
        var header = await ReadExactAsync(stream, 4);
        var length = header[3] switch
        {
            1 => 4,
            4 => 16,
            3 => (await ReadExactAsync(stream, 1))[0],
            _ => throw new InvalidOperationException("Invalid SOCKS5 response address type.")
        };
        return header.Concat(await ReadExactAsync(stream, length + 2)).ToArray();
    }

    private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int length)
    {
        var buffer = new byte[length];
        var offset = 0;
        while (offset < length)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(offset, length - offset));
            if (count == 0) throw new EndOfStreamException();
            offset += count;
        }
        return buffer;
    }

    private static Task<ReservedPort> ReservePortAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return Task.FromResult(new ReservedPort(listener));
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"SOCKS5 test failed: {message}");
    }

    private sealed class ReservedPort(TcpListener listener) : IAsyncDisposable
    {
        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        public ValueTask DisposeAsync()
        {
            listener.Stop();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class EchoServer : IAsyncDisposable
    {
        private readonly TcpListener listener;
        private readonly CancellationTokenSource cancellation = new();
        private readonly Task acceptTask;

        private EchoServer(TcpListener listener)
        {
            this.listener = listener;
            acceptTask = AcceptAsync();
        }

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public static async Task<EchoServer> StartAsync(IPAddress address) => await TryStartAsync(address) ?? throw new InvalidOperationException("Could not start local echo server.");

        public static Task<EchoServer?> TryStartAsync(IPAddress address)
        {
            try
            {
                var listener = new TcpListener(address, 0);
                listener.Start();
                return Task.FromResult<EchoServer?>(new EchoServer(listener));
            }
            catch (SocketException) { return Task.FromResult<EchoServer?>(null); }
        }

        private async Task AcceptAsync()
        {
            while (!cancellation.IsCancellationRequested)
            {
                try
                {
                    var client = await listener.AcceptTcpClientAsync(cancellation.Token);
                    _ = EchoAsync(client);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (ObjectDisposedException) { return; }
            }
        }

        private static async Task EchoAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                var buffer = new byte[4096];
                try
                {
                    while (true)
                    {
                        var count = await stream.ReadAsync(buffer);
                        if (count == 0) return;
                        await stream.WriteAsync(buffer.AsMemory(0, count));
                    }
                }
                catch (IOException) { }
            }
        }

        public async ValueTask DisposeAsync()
        {
            cancellation.Cancel();
            listener.Stop();
            try { await acceptTask; } catch (OperationCanceledException) { }
            cancellation.Dispose();
        }
    }
}

