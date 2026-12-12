using System.Text;

namespace ArcadeBasic.Runtime;

/// <summary>
/// A TCP connection as a BASIC text file: UTF-8 lines in both directions. Writes
/// end in CRLF; reads accept LF, CRLF and CR. Telnet IAC bytes are stripped.
/// NUL and other control characters are rejected, and a line, idle connection or
/// send that takes too long is closed.
/// </summary>
public sealed class TcpFile : BasicFile
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ITcpConnection _connection;
    private readonly TcpLimits _limits;
    private readonly byte[] _buffer = new byte[8192];
    private readonly List<byte> _lineBytes = new(256);
    private readonly Queue<string> _ready = new();
    private DateTime _lastActivity = DateTime.UtcNow;
    private DateTime? _lineStarted;
    private bool _sawCr;
    private bool _eof;
    private bool _disposed;
    private int _iacState;

    public TcpFile(ITcpConnection connection, TcpLimits? limits = null)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _limits = limits ?? TcpLimits.Default;
        PeerAddress = connection.PeerAddress;
    }

    public string PeerAddress { get; }

    public bool IsConnected => !_disposed && !_eof && _connection.Connected;

    public override bool CanRead => true;

    public override bool CanWrite => true;

    /// <summary>True when a complete line is waiting, or the peer closed after a
    /// partial line. Reads only bytes already available; never blocks.</summary>
    public bool LineReady()
    {
        if (_ready.Count > 0) return true;
        if (_eof) return false;
        Pump(block: false);
        return _ready.Count > 0;
    }

    public override string? ReadLine()
    {
        if (_ready.Count > 0) return _ready.Dequeue();
        if (_eof) return null;
        while (true)
        {
            Pump(block: true);
            if (_ready.Count > 0) return _ready.Dequeue();
            if (_eof) return null;
        }
    }

    public override void WriteLine(string text) => WriteCore(text + "\r\n");

    public override void Write(string text) => WriteCore(text);

    public override void Flush()
    {
        if (_disposed) return;
        try { _connection.Flush(); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            throw CloseWithError(7108, $"TCP send failed: {ex.Message}");
        }
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _connection.Dispose(); } catch { /* best effort */ }
    }

    private void WriteCore(string text)
    {
        if (_disposed) throw new BasicRuntimeException(7111, "TCP connection is closed");
        byte[] bytes;
        try { bytes = Utf8.GetBytes(text); }
        catch (EncoderFallbackException)
        {
            throw CloseWithError(7112, "TCP output is not valid UTF-8");
        }
        try
        {
            _connection.Write(bytes, 0, bytes.Length, _limits.SendTimeout);
            _connection.Flush();
        }
        catch (TimeoutException)
        {
            throw CloseWithError(7108, "TCP send timed out");
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            throw CloseWithError(7108, $"TCP send failed: {ex.Message}");
        }
    }

    /// <summary>Read one chunk into <see cref="_buffer"/> and add its bytes to the
    /// line buffer. A blocking call waits up to the line or idle deadline; a
    /// polling call checks those deadlines without waiting.</summary>
    private void Pump(bool block)
    {
        if (_eof || _disposed) return;

        int read;
        try
        {
            if (!block)
            {
                CheckDeadline();
                if (!_connection.DataAvailable)
                {
                    // A connection can close with no bytes waiting. Probe it so TCPREADY
                    // and TCPCONNECTED do not report a dead peer as alive.
                    if (_connection.Connected) return;
                    _eof = true;
                    if (_lineBytes.Count > 0) CompleteLine();
                    return;
                }
                read = _connection.Read(_buffer, 0, _buffer.Length, TimeSpan.Zero);
            }
            else
            {
                var now = DateTime.UtcNow;
                var timeout = _lineStarted is { } started
                    ? started + _limits.LineTimeout - now
                    : _lastActivity + _limits.IdleTimeout - now;
                if (timeout <= TimeSpan.Zero) ThrowTimeout();
                read = _connection.Read(_buffer, 0, _buffer.Length, timeout);
            }
        }
        catch (TimeoutException)
        {
            ThrowTimeout();
            return;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            throw CloseWithError(7111, $"TCP read failed: {ex.Message}");
        }

        if (read <= 0)
        {
            _eof = true;
            if (_lineBytes.Count > 0) CompleteLine();
            return;
        }

        _lastActivity = DateTime.UtcNow;
        for (var i = 0; i < read; i++) AddByte(_buffer[i]);
    }

    private void CheckDeadline()
    {
        var now = DateTime.UtcNow;
        var deadline = _lineStarted is { } started
            ? started + _limits.LineTimeout
            : _lastActivity + _limits.IdleTimeout;
        if (deadline <= now) ThrowTimeout();
    }

    private void AddByte(byte b)
    {
        // Telnet IAC: IAC (0xFF), then a command; WILL/WONT/DO/DONT also carry an option.
        if (_iacState == 1)
        {
            _iacState = b is >= 251 and <= 254 ? 2 : 0;
            return;
        }
        if (_iacState == 2)
        {
            _iacState = 0;
            return;
        }
        if (b == 255)
        {
            _iacState = 1;
            return;
        }

        if (_sawCr)
        {
            _sawCr = false;
            if (b == 10) return;
        }

        if (b == 13)
        {
            _sawCr = true;
            CompleteLine();
            return;
        }
        if (b == 10)
        {
            CompleteLine();
            return;
        }

        if ((b < 0x20 && b != 0x09) || b == 0x7f)
            throw CloseWithError(7110, "TCP input contains a control character");

        _lineStarted ??= DateTime.UtcNow;
        _lineBytes.Add(b);
        if (_lineBytes.Count > _limits.MaxLineBytes)
            throw CloseWithError(7105, $"TCP line is longer than {_limits.MaxLineBytes} bytes");
    }

    private void CompleteLine()
    {
        string text;
        try
        {
            text = Utf8.GetString(_lineBytes.ToArray());
        }
        catch (DecoderFallbackException)
        {
            throw CloseWithError(7110, "TCP input is not valid UTF-8");
        }
        foreach (var c in text)
        {
            if (char.IsControl(c) && c != '\t')
                throw CloseWithError(7110, "TCP input contains a control character");
        }
        _lineBytes.Clear();
        _lineStarted = null;
        _ready.Enqueue(text);
    }

    private void ThrowTimeout()
    {
        if (_lineStarted is not null)
            throw CloseWithError(7106, "TCP line timed out");
        throw CloseWithError(7107, "TCP connection was idle too long");
    }

    private BasicRuntimeException CloseWithError(int code, string message)
    {
        _eof = true;
        _disposed = true;
        try { _connection.Dispose(); } catch { /* best effort */ }
        return new BasicRuntimeException(code, message);
    }
}
