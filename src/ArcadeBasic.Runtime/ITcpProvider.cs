namespace ArcadeBasic.Runtime;

/// <summary>
/// The host's TCP implementation. The VM only sees this seam, so the browser
/// and desktop player can use <see cref="NullTcpProvider"/>, and tests can use
/// an in-memory provider.
/// </summary>
public interface ITcpProvider : IDisposable
{
    /// <summary>Bind a listener. <paramref name="address"/> is an IP literal or
    /// <c>localhost</c>; an empty string means 127.0.0.1. Returns null and an
    /// explanatory error on failure.</summary>
    ITcpListener? Listen(string address, int port, out string? error);

    /// <summary>Open an outbound connection. Returns null and an explanatory error
    /// on failure or timeout.</summary>
    ITcpConnection? Connect(string host, int port, out string? error);

    /// <summary>The ports this provider currently has listeners on.</summary>
    IReadOnlyList<int> ListeningPorts { get; }
}

/// <summary>One bound TCP listener.</summary>
public interface ITcpListener : IDisposable
{
    int Port { get; }

    /// <summary>Accept a pending client without blocking. Returns null when there is
    /// no pending client; <paramref name="error"/> is null for that case and set for
    /// a real failure (for example, the client limit).</summary>
    ITcpConnection? Accept(out string? error);
}

/// <summary>One TCP connection.</summary>
public interface ITcpConnection : IDisposable
{
    bool Connected { get; }

    /// <summary>The peer as <c>address:port</c>. IPv6 addresses are bracketed.</summary>
    string PeerAddress { get; }

    /// <summary>True when at least one byte can be read without blocking.</summary>
    bool DataAvailable { get; }

    /// <summary>Read at most <paramref name="count"/> bytes. A non-positive
    /// <paramref name="timeout"/> means "do not block": return 0 when no data is
    /// available. A positive timeout throws <see cref="TimeoutException"/> when no
    /// byte arrives in time. Returns 0 at end of stream.</summary>
    int Read(byte[] buffer, int offset, int count, TimeSpan timeout);

    /// <summary>Write the whole buffer or throw. A timeout throws
    /// <see cref="TimeoutException"/>; other I/O faults throw <see cref="IOException"/>.</summary>
    void Write(byte[] buffer, int offset, int count, TimeSpan timeout);

    void Flush();
}
