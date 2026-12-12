namespace ArcadeBasic.Runtime;

/// <summary>A listener held in a BASIC file channel. <c>CLOSE #</c> stops it.</summary>
public sealed class TcpListenerFile : BasicFile
{
    private readonly ITcpListener _listener;
    private bool _disposed;

    public TcpListenerFile(ITcpListener listener)
    {
        _listener = listener ?? throw new ArgumentNullException(nameof(listener));
    }

    public int Port => _listener.Port;

    public override bool CanRead => false;

    public override bool CanWrite => false;

    public ITcpConnection? Accept(out string? error) => _listener.Accept(out error);

    public override string? ReadLine() =>
        throw new BasicRuntimeException(7101, "channel is a TCP listener, not a connection");

    public override void WriteLine(string text) =>
        throw new BasicRuntimeException(7101, "channel is a TCP listener, not a connection");

    public override void Write(string text) =>
        throw new BasicRuntimeException(7101, "channel is a TCP listener, not a connection");

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _listener.Dispose();
    }
}
