namespace ArcadeBasic.Runtime;

/// <summary>
/// Limits for one TCP listener or connection. The defaults are the phase-1
/// limits: a slow or hostile client must not hold the single-threaded VM
/// forever. Tests and hosts can use shorter values.
/// </summary>
public sealed class TcpLimits
{
    public int MaxLineBytes { get; init; } = 64 * 1024;
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan LineTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan SendTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public int MaxClientsPerListener { get; init; } = 64;
    public int Backlog { get; init; } = 32;

    public static TcpLimits Default { get; } = new();
}
