using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using ArcadeBasic.Runtime;

namespace ArcadeBasic.Cli;

/// <summary>
/// The .NET sockets implementation of <see cref="ITcpProvider"/>. It enforces the
/// host's inbound policy: a non-loopback bind needs both --allow-remote and
/// --behind-proxy. Outbound connections are always allowed.
/// </summary>
internal sealed class DotNetTcpProvider : ITcpProvider
{
    private readonly TcpLimits _limits;
    private readonly bool _allowRemote;
    private readonly bool _behindProxy;
    private readonly Action<string>? _log;
    private readonly object _gate = new();
    private readonly List<DotNetTcpListener> _listeners = [];
    private readonly ConcurrentDictionary<DotNetTcpConnection, byte> _connections = new();
    private bool _disposed;

    public DotNetTcpProvider(TcpLimits limits, bool allowRemote, bool behindProxy, Action<string>? log = null)
    {
        _limits = limits;
        _allowRemote = allowRemote;
        _behindProxy = behindProxy;
        _log = log;
    }

    public IReadOnlyList<int> ListeningPorts
    {
        get
        {
            lock (_gate) return _listeners.Select(l => l.Port).ToArray();
        }
    }

    public ITcpListener? Listen(string address, int port, out string? error)
    {
        error = null;
        if (_disposed)
        {
            error = "network provider is closed";
            return null;
        }
        if (!TryBindAddress(address, out var bind, out error)) return null;
        if (!IPAddress.IsLoopback(bind) && !(_allowRemote && _behindProxy))
        {
            error = "remote bind refused: use serve --allow-remote --behind-proxy";
            return null;
        }

        try
        {
            var listener = new TcpListener(bind, port);
            listener.Start(_limits.Backlog);
            var actualPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            var wrapper = new DotNetTcpListener(this, listener, actualPort, _limits);
            lock (_gate)
            {
                if (_disposed)
                {
                    listener.Stop();
                    error = "network provider is closed";
                    return null;
                }
                _listeners.Add(wrapper);
            }
            if (!IPAddress.IsLoopback(bind))
            {
                _log?.Invoke($"warning: listening on {bind}:{actualPort}; traffic is not encrypted. Put a TLS proxy in front.");
            }
            return wrapper;
        }
        catch (SocketException ex)
        {
            error = "listen failed: " + ex.Message;
            return null;
        }
        catch (ArgumentException ex)
        {
            error = "listen failed: " + ex.Message;
            return null;
        }
    }

    public ITcpConnection? Connect(string host, int port, out string? error)
    {
        error = null;
        if (_disposed)
        {
            error = "network provider is closed";
            return null;
        }

        var deadline = DateTime.UtcNow + _limits.ConnectTimeout;
        IPAddress[] addresses;
        try
        {
            var lookup = Dns.GetHostAddressesAsync(host);
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero || !lookup.Wait(remaining))
            {
                _ = lookup.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                error = "connect timed out";
                return null;
            }
            addresses = lookup.GetAwaiter().GetResult();
        }
        catch (SocketException ex)
        {
            error = "connect failed: " + ex.Message;
            return null;
        }
        catch (ArgumentException ex)
        {
            error = "connect failed: " + ex.Message;
            return null;
        }
        catch (AggregateException ex)
        {
            error = "connect failed: " + (ex.InnerException?.Message ?? ex.Message);
            return null;
        }
        if (addresses.Length == 0)
        {
            error = "connect failed: no addresses for " + host;
            return null;
        }

        Exception? last = null;
        foreach (var address in addresses)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) break;
            var client = new TcpClient(address.AddressFamily);
            try
            {
                var task = client.ConnectAsync(address, port);
                if (!task.Wait(remaining))
                {
                    client.Dispose();
                    _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    last = new TimeoutException();
                    continue;
                }
                client.NoDelay = true;
                var connection = new DotNetTcpConnection(client, RemoveConnection);
                Track(connection);
                return connection;
            }
            catch (AggregateException ex)
            {
                client.Dispose();
                last = ex.InnerException ?? ex;
            }
            catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException)
            {
                client.Dispose();
                last = ex;
            }
        }

        error = last is TimeoutException
            ? "connect timed out"
            : "connect failed: " + (last?.Message ?? "no address accepted the connection");
        return null;
    }

    internal void Track(DotNetTcpConnection connection)
    {
        if (_disposed)
        {
            connection.Dispose();
            return;
        }
        _connections[connection] = 0;
    }

    private void RemoveConnection(DotNetTcpConnection connection)
    {
        _connections.TryRemove(connection, out _);
    }

    internal void RemoveListener(DotNetTcpListener listener)
    {
        lock (_gate) _listeners.Remove(listener);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        DotNetTcpListener[] listeners;
        lock (_gate)
        {
            listeners = _listeners.ToArray();
            _listeners.Clear();
        }
        foreach (var listener in listeners) listener.Dispose();
        foreach (var connection in _connections.Keys.ToArray()) connection.Dispose();
        _connections.Clear();
    }

    private static bool TryBindAddress(string address, out IPAddress bind, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(address) || address.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            bind = IPAddress.Loopback;
            return true;
        }
        if (IPAddress.TryParse(address.Trim(), out bind!)) return true;
        error = "bind address must be an IP address or localhost";
        bind = IPAddress.Loopback;
        return false;
    }
}

internal sealed class DotNetTcpListener : ITcpListener
{
    private readonly DotNetTcpProvider _provider;
    private readonly TcpListener _listener;
    private readonly TcpLimits _limits;
    private readonly int _port;
    private int _active;
    private bool _disposed;

    public DotNetTcpListener(DotNetTcpProvider provider, TcpListener listener, int port, TcpLimits limits)
    {
        _provider = provider;
        _listener = listener;
        _port = port;
        _limits = limits;
    }

    public int Port => _port;

    public ITcpConnection? Accept(out string? error)
    {
        error = null;
        if (_disposed)
        {
            error = "listener is closed";
            return null;
        }
        try
        {
            if (!_listener.Pending()) return null;
            var client = _listener.AcceptTcpClient();
            client.NoDelay = true;
            if (_active >= _limits.MaxClientsPerListener)
            {
                client.Dispose();
                error = "too many clients";
                return null;
            }
            Interlocked.Increment(ref _active);
            var connection = new DotNetTcpConnection(client, _ => Interlocked.Decrement(ref _active));
            _provider.Track(connection);
            return connection;
        }
        catch (SocketException ex)
        {
            error = "accept failed: " + ex.Message;
            return null;
        }
        catch (ObjectDisposedException)
        {
            error = "listener is closed";
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _listener.Stop(); } catch { /* best effort */ }
        _provider.RemoveListener(this);
    }
}

internal sealed class DotNetTcpConnection : ITcpConnection
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly Action<DotNetTcpConnection>? _onDispose;
    private readonly string _peer;
    private bool _eof;
    private bool _disposed;

    public DotNetTcpConnection(TcpClient client, Action<DotNetTcpConnection>? onDispose)
    {
        _client = client;
        _stream = client.GetStream();
        _onDispose = onDispose;
        _peer = FormatEndpoint(client.Client.RemoteEndPoint);
    }

    public bool Connected
    {
        get
        {
            if (_disposed || _eof) return false;
            try
            {
                // TcpClient.Connected is stale after the peer closes. A readable socket
                // with no bytes left is an orderly close.
                if (_client.Client.Poll(0, SelectMode.SelectRead) && _client.Available == 0)
                {
                    _eof = true;
                    return false;
                }
                return true;
            }
            catch (ObjectDisposedException)
            {
                _eof = true;
                return false;
            }
            catch (SocketException)
            {
                _eof = true;
                return false;
            }
        }
    }

    public string PeerAddress => _peer;

    public bool DataAvailable
    {
        get
        {
            if (_disposed || _eof) return false;
            try { return _client.Available > 0; }
            catch (ObjectDisposedException) { return false; }
            catch (SocketException) { return false; }
        }
    }

    public int Read(byte[] buffer, int offset, int count, TimeSpan timeout)
    {
        if (_disposed || _eof) return 0;
        try
        {
            if (timeout <= TimeSpan.Zero)
            {
                if (!DataAvailable) return 0;
                _stream.ReadTimeout = 1;
            }
            else
            {
                _stream.ReadTimeout = ToMilliseconds(timeout);
            }
            var read = _stream.Read(buffer, offset, count);
            if (read == 0) _eof = true;
            return read;
        }
        catch (IOException ex) when (IsTimeout(ex))
        {
            throw new TimeoutException("TCP read timed out");
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.TimedOut or SocketError.WouldBlock)
        {
            throw new TimeoutException("TCP read timed out");
        }
        catch (ObjectDisposedException)
        {
            return 0;
        }
    }

    public void Write(byte[] buffer, int offset, int count, TimeSpan timeout)
    {
        if (_disposed) throw new IOException("TCP connection is closed");
        try
        {
            _stream.WriteTimeout = ToMilliseconds(timeout);
            _stream.Write(buffer, offset, count);
            _stream.Flush();
        }
        catch (IOException ex) when (IsTimeout(ex))
        {
            throw new TimeoutException("TCP send timed out");
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.TimedOut or SocketError.WouldBlock)
        {
            throw new TimeoutException("TCP send timed out");
        }
        catch (ObjectDisposedException ex)
        {
            throw new IOException("TCP connection is closed", ex);
        }
    }

    public void Flush()
    {
        if (_disposed) return;
        try { _stream.Flush(); }
        catch (ObjectDisposedException) { /* closed */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _stream.Dispose(); } catch { /* best effort */ }
        try { _client.Dispose(); } catch { /* best effort */ }
        _onDispose?.Invoke(this);
    }

    private static int ToMilliseconds(TimeSpan timeout) =>
        (int)Math.Clamp(timeout.TotalMilliseconds, 1, int.MaxValue);

    private static bool IsTimeout(IOException ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is SocketException socket &&
                socket.SocketErrorCode is SocketError.TimedOut or SocketError.WouldBlock)
                return true;
        }
        return false;
    }

    private static string FormatEndpoint(EndPoint? endpoint)
    {
        if (endpoint is not IPEndPoint ip) return endpoint?.ToString() ?? "";
        return ip.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{ip.Address}]:{ip.Port}"
            : $"{ip.Address}:{ip.Port}";
    }
}
