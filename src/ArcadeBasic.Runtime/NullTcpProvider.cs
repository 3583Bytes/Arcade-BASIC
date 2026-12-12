namespace ArcadeBasic.Runtime;

/// <summary>The provider for hosts without sockets: the browser IDE, the player,
/// and tests that do not need networking. It never opens a socket.</summary>
public sealed class NullTcpProvider : ITcpProvider
{
    public static NullTcpProvider Instance { get; } = new();

    private static readonly int[] NoPorts = [];

    public IReadOnlyList<int> ListeningPorts => NoPorts;

    public ITcpListener? Listen(string address, int port, out string? error)
    {
        error = "network is not available in this host";
        return null;
    }

    public ITcpConnection? Connect(string host, int port, out string? error)
    {
        error = "network is not available in this host";
        return null;
    }

    public void Dispose() { }
}
