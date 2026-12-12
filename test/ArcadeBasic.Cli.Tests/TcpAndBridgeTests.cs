using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using ArcadeBasic.Runtime;
using FluentAssertions;

namespace ArcadeBasic.Cli.Tests;

public class TcpAndBridgeTests
{
    [Fact]
    public async Task ProviderEchoesOnLoopbackAndTracksItsListener()
    {
        using var provider = new DotNetTcpProvider(TcpLimits.Default, allowRemote: false, behindProxy: false);
        var listener = provider.Listen("127.0.0.1", 0, out var error);
        listener.Should().NotBeNull(error);
        provider.ListeningPorts.Should().Contain(listener!.Port);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, listener.Port);
        var server = Accept(listener);
        try
        {
            await client.GetStream().WriteAsync("hello\r\n"u8.ToArray());
            ReadExact(server, 5).Should().Equal("hello"u8.ToArray());

            var reply = "back\r\n"u8.ToArray();
            server.Write(reply, 0, reply.Length, TimeSpan.FromSeconds(2));
            var read = new byte[6];
            await client.GetStream().ReadExactlyAsync(read);
            Encoding.UTF8.GetString(read).Should().Be("back\r\n");
        }
        finally
        {
            server.Dispose();
        }

        var port = listener.Port;
        listener.Dispose();
        provider.ListeningPorts.Should().NotContain(port);
    }

    [Fact]
    public async Task ListenerRefusesMoreThanItsClientLimit()
    {
        using var provider = new DotNetTcpProvider(new TcpLimits { MaxClientsPerListener = 1 },
            allowRemote: false, behindProxy: false);
        var listener = provider.Listen("127.0.0.1", 0, out var error);
        listener.Should().NotBeNull(error);

        using var first = new TcpClient();
        await first.ConnectAsync(IPAddress.Loopback, listener!.Port);
        var accepted = TryAccept(listener);
        accepted.Connection.Should().NotBeNull(accepted.Error);

        using var second = new TcpClient();
        await second.ConnectAsync(IPAddress.Loopback, listener.Port);
        var refused = TryAccept(listener);
        refused.Connection.Should().BeNull();
        refused.Error.Should().Contain("too many clients");

        accepted.Connection!.Dispose();
        listener.Dispose();
    }

    [Fact]
    public void RemoteBindNeedsBothFlags()
    {
        using var noFlags = new DotNetTcpProvider(TcpLimits.Default, allowRemote: false, behindProxy: false);
        noFlags.Listen("0.0.0.0", 0, out var error).Should().BeNull();
        error.Should().Contain("remote bind refused");

        using var noProxy = new DotNetTcpProvider(TcpLimits.Default, allowRemote: true, behindProxy: false);
        noProxy.Listen("0.0.0.0", 0, out error).Should().BeNull();
        error.Should().Contain("remote bind refused");

        using var allowed = new DotNetTcpProvider(TcpLimits.Default, allowRemote: true, behindProxy: true);
        var listener = allowed.Listen("0.0.0.0", 0, out error);
        listener.Should().NotBeNull(error);
        listener!.Dispose();
    }

    [Fact]
    public async Task BridgeRequiresTheTokenCookieAndTheRightHost()
    {
        using var echo = new EchoServer();
        using var bridge = new WebTerminal(new FixedProvider(echo.Port), 0);
        bridge.Start();
        using var http = NewClient(bridge);

        (await http.GetAsync("")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await http.GetAsync($"?token=wrong")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var tokenResponse = await http.GetAsync($"?token={bridge.Token}");
        tokenResponse.StatusCode.Should().Be(HttpStatusCode.SeeOther);
        tokenResponse.Headers.TryGetValues("Set-Cookie", out var cookies).Should().BeTrue();
        var cookie = cookies!.Single();
        cookie.Should().Contain("HttpOnly").And.Contain("SameSite=Strict");

        using var pageRequest = new HttpRequestMessage(HttpMethod.Get, "");
        pageRequest.Headers.Add("Cookie", $"arcade_terminal={bridge.Token}");
        var page = await http.SendAsync(pageRequest);
        page.StatusCode.Should().Be(HttpStatusCode.OK);
        page.Content.Headers.ContentType!.MediaType.Should().Be("text/html");
        page.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("frame-ancestors 'none'");
        page.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();

        using var portsRequest = new HttpRequestMessage(HttpMethod.Get, "ports");
        portsRequest.Headers.Add("Cookie", $"arcade_terminal={bridge.Token}");
        var ports = await http.SendAsync(portsRequest);
        (await ports.Content.ReadAsStringAsync()).Should().Be($"[{echo.Port}]");

        using var badHost = new HttpRequestMessage(HttpMethod.Get, "");
        badHost.Headers.Host = "evil.example";
        badHost.Headers.Add("Cookie", $"arcade_terminal={bridge.Token}");
        (await http.SendAsync(badHost)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task BridgeRejectsMoreThanOneHundredHeaderLines()
    {
        using var echo = new EchoServer();
        using var bridge = new WebTerminal(new FixedProvider(echo.Port), 0);
        bridge.Start();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, bridge.Port, cts.Token);

        var request = new StringBuilder();
        request.Append("GET / HTTP/1.1\r\n");
        request.Append($"Host: 127.0.0.1:{bridge.Port}\r\n");
        for (var i = 0; i <= 100; i++) request.Append($"X-Test-{i}: value\r\n");
        request.Append("\r\n");
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(request.ToString()), cts.Token);

        using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
        var status = await reader.ReadLineAsync(cts.Token);
        status.Should().Contain("431");
    }

    [Fact]
    public async Task BridgeEchoesOverWebSocketAndRejectsOversizedInput()
    {
        using var echo = new EchoServer();
        using var bridge = new WebTerminal(new FixedProvider(echo.Port), 0);
        bridge.Start();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var ws = NewWebSocket(bridge);

        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{bridge.Port}/ws?port={echo.Port}"), cts.Token);
        await ws.SendAsync("hello"u8.ToArray(), WebSocketMessageType.Text, true, cts.Token);
        var buffer = new byte[4096];
        var message = await ws.ReceiveAsync(buffer, cts.Token);
        message.MessageType.Should().Be(WebSocketMessageType.Text);
        Encoding.UTF8.GetString(buffer, 0, message.Count).Should().Contain("hello");

        var oversized = new string('x', 70 * 1024);
        var closed = false;
        try
        {
            await ws.SendAsync(Encoding.UTF8.GetBytes(oversized), WebSocketMessageType.Text, true, cts.Token);
            while (!closed)
            {
                var frame = await ws.ReceiveAsync(buffer, cts.Token);
                if (frame.MessageType == WebSocketMessageType.Close) closed = true;
            }
        }
        catch (WebSocketException)
        {
            closed = true;
        }
        closed.Should().BeTrue();
    }

    [Fact]
    public async Task BridgeRejectsWrongOriginAndUnregisteredPort()
    {
        using var echo = new EchoServer();
        using var bridge = new WebTerminal(new FixedProvider(echo.Port), 0);
        bridge.Start();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        using var badOrigin = NewWebSocket(bridge, "http://evil.example");
        var origin = () => badOrigin.ConnectAsync(
            new Uri($"ws://127.0.0.1:{bridge.Port}/ws?port={echo.Port}"), cts.Token);
        await origin.Should().ThrowAsync<WebSocketException>();

        using var badPort = NewWebSocket(bridge);
        var port = () => badPort.ConnectAsync(
            new Uri($"ws://127.0.0.1:{bridge.Port}/ws?port=1"), cts.Token);
        await port.Should().ThrowAsync<WebSocketException>();
    }

    private static HttpClient NewClient(WebTerminal bridge)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
        };
        return new HttpClient(handler)
        {
            BaseAddress = new Uri($"http://127.0.0.1:{bridge.Port}/"),
        };
    }

    private static ClientWebSocket NewWebSocket(WebTerminal bridge, string? origin = null)
    {
        var ws = new ClientWebSocket();
        ws.Options.Cookies = new CookieContainer();
        ws.Options.Cookies.Add(new Uri($"http://127.0.0.1:{bridge.Port}/"),
            new Cookie("arcade_terminal", bridge.Token));
        ws.Options.SetRequestHeader("Origin", origin ?? $"http://127.0.0.1:{bridge.Port}");
        return ws;
    }

    private static ITcpConnection Accept(ITcpListener listener)
    {
        var result = TryAccept(listener);
        return result.Connection ?? throw new InvalidOperationException(result.Error);
    }

    private static (ITcpConnection? Connection, string? Error) TryAccept(ITcpListener listener)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            var connection = listener.Accept(out var error);
            if (connection is not null || error is not null) return (connection, error);
            Thread.Sleep(10);
        }
        throw new TimeoutException("no TCP client was accepted");
    }

    private static byte[] ReadExact(ITcpConnection connection, int count)
    {
        var buffer = new byte[count];
        var filled = 0;
        while (filled < count)
        {
            var read = connection.Read(buffer, filled, count - filled, TimeSpan.FromSeconds(2));
            if (read == 0) throw new IOException("connection closed");
            filled += read;
        }
        return buffer;
    }

    private sealed class FixedProvider(int port) : ITcpProvider
    {
        public IReadOnlyList<int> ListeningPorts => [port];

        public ITcpListener? Listen(string address, int port, out string? error)
        {
            error = null;
            return null;
        }

        public ITcpConnection? Connect(string host, int port, out string? error)
        {
            error = null;
            try
            {
                var client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                client.NoDelay = true;
                return new DotNetTcpConnection(client, null);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        public void Dispose() { }
    }

    private sealed class EchoServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();

        public EchoServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(AcceptLoop);
        }

        public int Port { get; }

        private async Task AcceptLoop()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception)
                {
                    return;
                }
                _ = Task.Run(() => Echo(client));
            }
        }

        private async Task Echo(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                var buffer = new byte[4096];
                try
                {
                    int read;
                    while ((read = await stream.ReadAsync(buffer, _stop.Token)) > 0)
                        await stream.WriteAsync(buffer.AsMemory(0, read), _stop.Token);
                }
                catch (Exception)
                {
                    // The test closed the client.
                }
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
        }
    }
}
