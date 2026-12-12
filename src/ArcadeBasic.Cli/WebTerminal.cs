using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using ArcadeBasic.Runtime;

namespace ArcadeBasic.Cli;

/// <summary>
/// The local browser terminal for <c>serve --web</c>. It listens on 127.0.0.1
/// only, serves a fixed page, and bridges a WebSocket to a port the BASIC program
/// itself is listening on. It is an admin tool, not a public gateway.
/// </summary>
public sealed class WebTerminal : IDisposable
{
    private const int MaxHeaderBytes = 64 * 1024;
    private const int MaxRequestLineBytes = 8 * 1024;
    private const int MaxHeaders = 100;
    private const int MaxMessageBytes = 64 * 1024;
    private const int MaxHttpClients = 16;
    private const string CookieName = "arcade_terminal";
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    private static readonly Lazy<byte[]> PageHtml = new(() => LoadResource("WebTerminal.index.html"));
    private static readonly Lazy<byte[]> PageJs = new(() => LoadResource("WebTerminal.app.js"));
    private static readonly Lazy<byte[]> PageCss = new(() => LoadResource("WebTerminal.app.css"));
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ITcpProvider _provider;
    private readonly int _requestedPort;
    private readonly Action<string>? _log;
    private readonly SemaphoreSlim _slots = new(MaxHttpClients, MaxHttpClients);
    private readonly CancellationTokenSource _stop = new();
    private TcpListener? _listener;
    private Task? _acceptTask;
    private bool _disposed;

    public WebTerminal(ITcpProvider provider, int port, Action<string>? log = null)
    {
        _provider = provider;
        _requestedPort = port;
        _log = log;
        Token = NewToken();
    }

    public string Token { get; }

    public int Port { get; private set; }

    public string Url => $"http://127.0.0.1:{Port}/?token={Token}";

    public void Start()
    {
        if (_listener is not null) throw new InvalidOperationException("web terminal already started");
        var listener = new TcpListener(IPAddress.Loopback, _requestedPort);
        listener.Start(MaxHttpClients);
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _acceptTask = Task.Run(AcceptLoop);
    }

    private async Task AcceptLoop()
    {
        var listener = _listener!;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    return;
                }

                if (!_slots.Wait(0))
                {
                    client.Dispose();
                    continue;
                }
                _ = HandleClientAsync(client);
            }
        }
        catch (Exception ex)
        {
            if (!_stop.IsCancellationRequested) _log?.Invoke("web terminal stopped: " + ex.Message);
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        try
        {
            client.NoDelay = true;
            using (client)
            using (var stream = client.GetStream())
            {
                HttpRequest request;
                try
                {
                    request = await ReadRequestAsync(stream, _stop.Token);
                }
                catch (HttpStatusException ex)
                {
                    await WriteResponseAsync(stream, ex.Status, ex.Reason, TextPlain, Encoding.UTF8.GetBytes(ex.Message + "\n"));
                    return;
                }

                if (!HostAllowed(request.Headers))
                {
                    await WriteResponseAsync(stream, 403, "Forbidden", TextPlain, Encoding.UTF8.GetBytes("Forbidden.\n"));
                    return;
                }

                var target = request.Target;
                var query = "";
                var question = target.IndexOf('?');
                if (question >= 0)
                {
                    query = target[(question + 1)..];
                    target = target[..question];
                }

                switch (target)
                {
                    case "/":
                        {
                            var token = QueryValue(query, "token");
                            if (token is not null)
                            {
                                if (!FixedEquals(token, Token))
                                {
                                    await WriteResponseAsync(stream, 401, "Unauthorized", TextPlain,
                                        Encoding.UTF8.GetBytes("Open the URL printed by serve --web.\n"));
                                    return;
                                }
                                await WriteResponseAsync(stream, 303, "See Other", TextPlain, [],
                                    "Location: /",
                                    $"Set-Cookie: {CookieName}={Token}; HttpOnly; SameSite=Strict; Path=/");
                                return;
                            }
                            if (!IsAuthorized(request))
                            {
                                await WriteResponseAsync(stream, 401, "Unauthorized", TextPlain,
                                    Encoding.UTF8.GetBytes("Open the URL printed by serve --web.\n"));
                                return;
                            }
                            await WriteResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", PageHtml.Value);
                            return;
                        }
                    case "/app.js":
                        if (!IsAuthorized(request)) { await Unauthorized(stream); return; }
                        await WriteResponseAsync(stream, 200, "OK", "text/javascript; charset=utf-8", PageJs.Value);
                        return;
                    case "/app.css":
                        if (!IsAuthorized(request)) { await Unauthorized(stream); return; }
                        await WriteResponseAsync(stream, 200, "OK", "text/css; charset=utf-8", PageCss.Value);
                        return;
                    case "/ports":
                        if (!IsAuthorized(request)) { await Unauthorized(stream); return; }
                        {
                            var ports = _provider.ListeningPorts;
                            var json = "[" + string.Join(",", ports) + "]";
                            await WriteResponseAsync(stream, 200, "OK", "application/json; charset=utf-8",
                                Encoding.UTF8.GetBytes(json));
                            return;
                        }
                    case "/ws":
                        if (!IsAuthorized(request)) { await Unauthorized(stream); return; }
                        await HandleWebSocketAsync(stream, request, query);
                        return;
                    default:
                        await WriteResponseAsync(stream, 404, "Not Found", TextPlain, Encoding.UTF8.GetBytes("Not found.\n"));
                        return;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // The browser closed a connection; this is normal.
        }
        catch (Exception ex)
        {
            _log?.Invoke("web terminal request failed: " + ex.Message);
        }
        finally
        {
            _slots.Release();
        }
    }

    private async Task Unauthorized(NetworkStream stream) =>
        await WriteResponseAsync(stream, 401, "Unauthorized", TextPlain,
            Encoding.UTF8.GetBytes("Open the URL printed by serve --web.\n"));

    private async Task HandleWebSocketAsync(NetworkStream stream, HttpRequest request, string query)
    {
        if (!TokenIn(request.Headers, "Upgrade", "websocket") ||
            !TokenIn(request.Headers, "Connection", "upgrade") ||
            !request.Headers.TryGetValue("Sec-WebSocket-Version", out var version) ||
            version.Trim() != "13" ||
            !request.Headers.TryGetValue("Sec-WebSocket-Key", out var key) ||
            !ValidWebSocketKey(key))
        {
            await WriteResponseAsync(stream, 400, "Bad Request", TextPlain, Encoding.UTF8.GetBytes("Bad WebSocket request.\n"));
            return;
        }

        if (!request.Headers.TryGetValue("Origin", out var origin) || !OriginAllowed(origin))
        {
            await WriteResponseAsync(stream, 403, "Forbidden", TextPlain, Encoding.UTF8.GetBytes("Origin refused.\n"));
            return;
        }

        if (!int.TryParse(QueryValue(query, "port"), out var port) ||
            port < 1 || port > 65535 ||
            !_provider.ListeningPorts.Contains(port))
        {
            await WriteResponseAsync(stream, 400, "Bad Request", TextPlain, Encoding.UTF8.GetBytes("That port is not listening.\n"));
            return;
        }

        ITcpConnection? backend = null;
        try
        {
            backend = _provider.Connect("localhost", port, out _);
        }
        catch (Exception)
        {
            backend?.Dispose();
            backend = null;
        }
        if (backend is null)
        {
            await WriteResponseAsync(stream, 502, "Bad Gateway", TextPlain,
                Encoding.UTF8.GetBytes("The BASIC listener is not accepting connections.\n"));
            return;
        }

        using (backend)
        {
            var keyBytes = Encoding.ASCII.GetBytes(key.Trim() + WebSocketGuid);
            var accept = Convert.ToBase64String(SHA1.HashData(keyBytes));
            var response = "HTTP/1.1 101 Switching Protocols\r\n" +
                           "Upgrade: websocket\r\n" +
                           "Connection: Upgrade\r\n" +
                           $"Sec-WebSocket-Accept: {accept}\r\n" +
                           "Cache-Control: no-store\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(response));
            await stream.FlushAsync();
            await RunWebSocketAsync(stream, backend, request.Remainder, _stop.Token);
        }
    }

    private async Task RunWebSocketAsync(NetworkStream client, ITcpConnection backend, byte[] remainder, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
        var sendLock = new SemaphoreSlim(1, 1);
        var backendTask = PumpBackendAsync(backend, client, sendLock, linked.Token);
        var clientTask = PumpClientAsync(client, backend, remainder, sendLock, linked.Token);
        await Task.WhenAny(backendTask, clientTask);
        linked.Cancel();
        try { await Task.WhenAll(backendTask, clientTask); }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // Either side closing is the normal end of the bridge.
        }
    }

    private async Task PumpBackendAsync(ITcpConnection backend, NetworkStream client, SemaphoreSlim sendLock, CancellationToken token)
    {
        var buffer = new byte[4096];
        var decoder = Encoding.UTF8.GetDecoder();
        var chars = new char[Encoding.UTF8.GetMaxCharCount(buffer.Length)];
        try
        {
            while (!token.IsCancellationRequested)
            {
                int read;
                try
                {
                    // The provider seam is synchronous. Run each poll off the
                    // async pump so the client side can read at the same time.
                    read = await Task.Run(
                        () => backend.Read(buffer, 0, buffer.Length, TimeSpan.FromMilliseconds(250)), token);
                }
                catch (TimeoutException)
                {
                    continue;
                }
                if (read <= 0) break;
                var count = decoder.GetChars(buffer, 0, read, chars, 0);
                if (count > 0) await SendTextAsync(client, new string(chars, 0, count), sendLock, token);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            return;
        }

        await TrySendCloseAsync(client, 1000, "", sendLock);
    }

    private async Task PumpClientAsync(NetworkStream client, ITcpConnection backend, byte[] remainder,
        SemaphoreSlim sendLock, CancellationToken token)
    {
        var reader = new WebSocketReader(client, remainder);
        MemoryStream? fragment = null;
        var fragmentOpcode = 0;

        try
        {
            while (!token.IsCancellationRequested)
            {
                var frame = await reader.ReadFrameAsync(token);
                if (frame.Opcode >= 8)
                {
                    if (!frame.Fin || frame.Payload.Length > 125)
                        throw new WebSocketProtocolException(1002, "bad control frame");
                    switch (frame.Opcode)
                    {
                        case 8:
                            await TrySendCloseAsync(client, 1000, "", sendLock);
                            return;
                        case 9:
                            await SendFrameAsync(client, 10, frame.Payload, sendLock, token);
                            break;
                        case 10:
                            break;
                        default:
                            throw new WebSocketProtocolException(1002, "unknown control frame");
                    }
                    continue;
                }

                if (frame.Opcode == 0)
                {
                    if (fragment is null) throw new WebSocketProtocolException(1002, "unexpected continuation");
                    fragment.Write(frame.Payload, 0, frame.Payload.Length);
                    if (fragment.Length > MaxMessageBytes) throw new WebSocketProtocolException(1009, "message too large");
                    if (frame.Fin)
                    {
                        var payload = fragment.ToArray();
                        var opcode = fragmentOpcode;
                        fragment = null;
                        await HandleMessageAsync(opcode, payload, backend, token);
                    }
                    continue;
                }

                if (frame.Opcode is 1 or 2)
                {
                    if (fragment is not null) throw new WebSocketProtocolException(1002, "new message inside a fragment");
                    if (!frame.Fin)
                    {
                        fragment = new MemoryStream();
                        fragmentOpcode = frame.Opcode;
                        fragment.Write(frame.Payload, 0, frame.Payload.Length);
                        if (fragment.Length > MaxMessageBytes) throw new WebSocketProtocolException(1009, "message too large");
                        continue;
                    }
                    await HandleMessageAsync(frame.Opcode, frame.Payload, backend, token);
                    continue;
                }

                throw new WebSocketProtocolException(1002, "unknown frame");
            }
        }
        catch (WebSocketProtocolException ex)
        {
            await TrySendCloseAsync(client, ex.Code, ex.Message, sendLock);
        }
        catch (TimeoutException)
        {
            await TrySendCloseAsync(client, 1011, "backend send timed out", sendLock);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // The tab or the backend went away.
        }
    }

    private static async Task HandleMessageAsync(int opcode, byte[] payload, ITcpConnection backend, CancellationToken token)
    {
        if (opcode == 2) throw new WebSocketProtocolException(1003, "binary frames are not supported");
        if (payload.Length > MaxMessageBytes) throw new WebSocketProtocolException(1009, "message too large");

        string text;
        try
        {
            text = StrictUtf8.GetString(payload);
        }
        catch (DecoderFallbackException)
        {
            throw new WebSocketProtocolException(1007, "invalid UTF-8");
        }
        foreach (var c in text)
        {
            if (char.IsControl(c) && c != '\t')
                throw new WebSocketProtocolException(1007, "control character in input");
        }

        var bytes = Encoding.UTF8.GetBytes(text + "\r\n");
        await Task.Run(() =>
        {
            backend.Write(bytes, 0, bytes.Length, TcpLimits.Default.SendTimeout);
            backend.Flush();
        }, token);
    }

    private static async Task SendTextAsync(NetworkStream client, string text, SemaphoreSlim sendLock, CancellationToken token) =>
        await SendFrameAsync(client, 1, Encoding.UTF8.GetBytes(text), sendLock, token);

    private static async Task SendFrameAsync(NetworkStream client, int opcode, byte[] payload, SemaphoreSlim sendLock,
        CancellationToken token)
    {
        var header = new List<byte>(10) { (byte)(0x80 | opcode) };
        if (payload.Length <= 125)
        {
            header.Add((byte)payload.Length);
        }
        else if (payload.Length <= 65535)
        {
            header.Add(126);
            header.Add((byte)(payload.Length >> 8));
            header.Add((byte)payload.Length);
        }
        else
        {
            header.Add(127);
            for (var i = 7; i >= 0; i--) header.Add((byte)((long)payload.Length >> (8 * i)));
        }

        await sendLock.WaitAsync(token);
        try
        {
            var head = header.ToArray();
            await client.WriteAsync(head, 0, head.Length, token);
            await client.WriteAsync(payload, 0, payload.Length, token);
            await client.FlushAsync(token);
        }
        finally
        {
            sendLock.Release();
        }
    }

    private static async Task TrySendCloseAsync(NetworkStream client, int code, string reason, SemaphoreSlim sendLock)
    {
        try
        {
            var reasonBytes = Encoding.UTF8.GetBytes(reason);
            if (reasonBytes.Length > 123) Array.Resize(ref reasonBytes, 123);
            var payload = new byte[2 + reasonBytes.Length];
            payload[0] = (byte)(code >> 8);
            payload[1] = (byte)code;
            reasonBytes.CopyTo(payload, 2);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await SendFrameAsync(client, 8, payload, sendLock, timeout.Token);
        }
        catch
        {
            // The peer is already gone.
        }
    }

    private async Task<HttpRequest> ReadRequestAsync(NetworkStream stream, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var buffer = new byte[4096];
        var data = new List<byte>(1024);

        while (true)
        {
            if (data.Count > MaxHeaderBytes) throw new HttpStatusException(431, "Request Header Fields Too Large");
            int read;
            try
            {
                read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), timeout.Token);
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                throw new HttpStatusException(408, "Request Timeout");
            }
            if (read == 0) throw new HttpStatusException(400, "Bad Request");
            for (var i = 0; i < read; i++) data.Add(buffer[i]);

            for (var i = 0; i + 3 < data.Count; i++)
            {
                if (data[i] != 13 || data[i + 1] != 10 || data[i + 2] != 13 || data[i + 3] != 10) continue;
                var headerBytes = data.GetRange(0, i).ToArray();
                var remainder = data.GetRange(i + 4, data.Count - i - 4).ToArray();
                return ParseRequest(headerBytes, remainder);
            }
        }
    }

    private static HttpRequest ParseRequest(byte[] headerBytes, byte[] remainder)
    {
        if (headerBytes.Length > MaxHeaderBytes) throw new HttpStatusException(431, "Request Header Fields Too Large");
        var text = Encoding.ASCII.GetString(headerBytes);
        var lines = text.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0 || lines[0].Length > MaxRequestLineBytes)
            throw new HttpStatusException(414, "URI Too Long");

        var parts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !parts[2].StartsWith("HTTP/", StringComparison.Ordinal))
            throw new HttpStatusException(400, "Bad Request");
        if (!string.Equals(parts[0], "GET", StringComparison.OrdinalIgnoreCase))
            throw new HttpStatusException(405, "Method Not Allowed");
        if (!parts[1].StartsWith('/') || parts[1].Length > MaxRequestLineBytes)
            throw new HttpStatusException(414, "URI Too Long");

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var headerCount = 0;
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            var colon = lines[i].IndexOf(':');
            if (colon <= 0) throw new HttpStatusException(400, "Bad Request");
            var name = lines[i][..colon].Trim();
            var value = lines[i][(colon + 1)..].Trim();
            if (name.Length == 0) throw new HttpStatusException(400, "Bad Request");
            if (headers.TryGetValue(name, out var old)) headers[name] = old + ", " + value;
            else headers[name] = value;
            if (++headerCount > MaxHeaders) throw new HttpStatusException(431, "Request Header Fields Too Large");
        }

        return new HttpRequest(parts[1], headers, remainder);
    }

    private bool HostAllowed(Dictionary<string, string> headers) =>
        headers.TryGetValue("Host", out var host) &&
        (host.Equals($"127.0.0.1:{Port}", StringComparison.OrdinalIgnoreCase) ||
         host.Equals($"localhost:{Port}", StringComparison.OrdinalIgnoreCase));

    private bool OriginAllowed(string origin) =>
        origin.Equals($"http://127.0.0.1:{Port}", StringComparison.OrdinalIgnoreCase) ||
        origin.Equals($"http://localhost:{Port}", StringComparison.OrdinalIgnoreCase);

    private bool IsAuthorized(HttpRequest request)
    {
        if (!request.Headers.TryGetValue("Cookie", out var header)) return false;
        foreach (var part in header.Split(';'))
        {
            var equals = part.IndexOf('=');
            if (equals <= 0) continue;
            if (part[..equals].Trim() == CookieName && FixedEquals(part[(equals + 1)..].Trim(), Token)) return true;
        }
        return false;
    }

    private static bool TokenIn(Dictionary<string, string> headers, string name, string token) =>
        headers.TryGetValue(name, out var value) &&
        value.Split(',').Any(part => part.Trim().Equals(token, StringComparison.OrdinalIgnoreCase));

    private static bool ValidWebSocketKey(string key)
    {
        try
        {
            return Convert.FromBase64String(key.Trim()).Length == 16;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string? QueryValue(string query, string name)
    {
        foreach (var part in query.Split('&'))
        {
            var equals = part.IndexOf('=');
            var key = equals < 0 ? part : part[..equals];
            if (key == name) return equals < 0 ? "" : part[(equals + 1)..];
        }
        return null;
    }

    private static bool FixedEquals(string a, string b)
    {
        var left = Encoding.UTF8.GetBytes(a);
        var right = Encoding.UTF8.GetBytes(b);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    private string ContentSecurityPolicy =>
        $"default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self' ws://127.0.0.1:{Port} ws://localhost:{Port}; img-src 'self' data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    private const string TextPlain = "text/plain; charset=utf-8";

    private async Task WriteResponseAsync(NetworkStream stream, int status, string reason, string contentType,
        byte[] body, params string[] extraHeaders)
    {
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
        head.Append("Content-Type: ").Append(contentType).Append("\r\n");
        head.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        head.Append("Connection: close\r\n");
        head.Append("Cache-Control: no-store\r\n");
        head.Append("X-Content-Type-Options: nosniff\r\n");
        head.Append("X-Frame-Options: DENY\r\n");
        head.Append("Referrer-Policy: no-referrer\r\n");
        head.Append("Content-Security-Policy: ").Append(ContentSecurityPolicy).Append("\r\n");
        foreach (var header in extraHeaders) head.Append(header).Append("\r\n");
        head.Append("\r\n");

        var headBytes = Encoding.ASCII.GetBytes(head.ToString());
        await stream.WriteAsync(headBytes);
        if (body.Length > 0) await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    private static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

    private static byte[] LoadResource(string name)
    {
        using var stream = typeof(WebTerminal).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("missing embedded terminal resource " + name);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop.Cancel();
        try { _listener?.Stop(); } catch { /* best effort */ }
        try { _acceptTask?.Wait(TimeSpan.FromSeconds(1)); } catch { /* best effort */ }
    }

    private sealed record HttpRequest(string Target, Dictionary<string, string> Headers, byte[] Remainder);

    private sealed class HttpStatusException : Exception
    {
        public HttpStatusException(int status, string reason) : base(reason)
        {
            Status = status;
            Reason = reason;
        }

        public int Status { get; }
        public string Reason { get; }
    }

    private sealed class WebSocketProtocolException : Exception
    {
        public WebSocketProtocolException(int code, string message) : base(message) => Code = code;
        public int Code { get; }
    }

    private readonly record struct WsFrame(bool Fin, int Opcode, byte[] Payload);

    private sealed class WebSocketReader
    {
        private readonly NetworkStream _stream;
        private readonly byte[] _prefix;
        private int _prefixOffset;

        public WebSocketReader(NetworkStream stream, byte[] prefix)
        {
            _stream = stream;
            _prefix = prefix;
        }

        public async Task<WsFrame> ReadFrameAsync(CancellationToken token)
        {
            var first = new byte[2];
            await ReadExactAsync(first, 2, token);
            var fin = (first[0] & 0x80) != 0;
            var reserved = first[0] & 0x70;
            var opcode = first[0] & 0x0f;
            var masked = (first[1] & 0x80) != 0;
            long length = first[1] & 0x7f;

            if (reserved != 0) throw new WebSocketProtocolException(1002, "reserved bits set");
            if (!masked) throw new WebSocketProtocolException(1002, "client frame is not masked");
            if (length == 126)
            {
                var extended = new byte[2];
                await ReadExactAsync(extended, 2, token);
                length = (extended[0] << 8) | extended[1];
            }
            else if (length == 127)
            {
                var extended = new byte[8];
                await ReadExactAsync(extended, 8, token);
                if ((extended[0] & 0x80) != 0) throw new WebSocketProtocolException(1002, "bad frame length");
                length = 0;
                for (var i = 0; i < 8; i++) length = (length << 8) | extended[i];
            }

            if (opcode is not (0 or 1 or 2 or 8 or 9 or 10))
                throw new WebSocketProtocolException(1002, "unknown opcode");
            if (length > MaxMessageBytes)
                throw new WebSocketProtocolException(1009, "message too large");
            if (opcode >= 8 && (!fin || length > 125))
                throw new WebSocketProtocolException(1002, "bad control frame");

            var mask = new byte[4];
            await ReadExactAsync(mask, 4, token);
            var payload = new byte[(int)length];
            if (length > 0)
            {
                await ReadExactAsync(payload, payload.Length, token);
                for (var i = 0; i < payload.Length; i++) payload[i] ^= mask[i & 3];
            }
            return new WsFrame(fin, opcode, payload);
        }

        private async Task ReadExactAsync(byte[] destination, int count, CancellationToken token)
        {
            var filled = 0;
            if (_prefixOffset < _prefix.Length)
            {
                var take = Math.Min(count, _prefix.Length - _prefixOffset);
                Array.Copy(_prefix, _prefixOffset, destination, 0, take);
                _prefixOffset += take;
                filled = take;
            }
            while (filled < count)
            {
                var read = await _stream.ReadAsync(destination.AsMemory(filled, count - filled), token);
                if (read == 0) throw new IOException("WebSocket closed");
                filled += read;
            }
        }
    }
}
