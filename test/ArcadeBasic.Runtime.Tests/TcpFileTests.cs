using System.Text;
using ArcadeBasic.Runtime;
using FluentAssertions;

namespace ArcadeBasic.Runtime.Tests;

public class TcpFileTests
{
    [Fact]
    public void ReadsLfCrLfCrAndFinalPartialLine()
    {
        using var connection = new MemoryConnection();
        connection.Add("a\nb\r\nc\rd"u8.ToArray());
        connection.Close();
        using var file = new TcpFile(connection);

        file.ReadLine().Should().Be("a");
        file.ReadLine().Should().Be("b");
        file.ReadLine().Should().Be("c");
        file.ReadLine().Should().Be("d");
        file.ReadLine().Should().BeNull();
    }

    [Fact]
    public void StripsTelnetIacNegotiation()
    {
        using var connection = new MemoryConnection();
        connection.Add([255, 251, 1, (byte)'o', (byte)'k', 10]);
        using var file = new TcpFile(connection);

        file.ReadLine().Should().Be("ok");
    }

    [Fact]
    public void WritesCrLfAndRawText()
    {
        using var connection = new MemoryConnection();
        using var file = new TcpFile(connection);

        file.WriteLine("hello");
        file.Write("!");

        Encoding.UTF8.GetString(connection.Written.ToArray()).Should().Be("hello\r\n!");
    }

    [Fact]
    public void SendTimeoutClosesTheConnection()
    {
        using var connection = new MemoryConnection { FailWrites = true };
        using var file = new TcpFile(connection);

        var act = () => file.WriteLine("hello");

        act.Should().Throw<BasicRuntimeException>().Which.TypeCode.Should().Be(7108);
    }

    [Fact]
    public void RejectsNulAndOtherControls()
    {
        using var connection = new MemoryConnection();
        connection.Add("a\0b\n"u8.ToArray());
        using var file = new TcpFile(connection);

        var act = () => file.ReadLine();

        act.Should().Throw<BasicRuntimeException>().Which.TypeCode.Should().Be(7110);
    }

    [Fact]
    public void RejectsAnOversizedLine()
    {
        using var connection = new MemoryConnection();
        connection.Add("12345\n"u8.ToArray());
        using var file = new TcpFile(connection, new TcpLimits { MaxLineBytes = 4 });

        var act = () => file.ReadLine();

        act.Should().Throw<BasicRuntimeException>().Which.TypeCode.Should().Be(7105);
    }

    [Fact]
    public void TimesOutAnIdleConnection()
    {
        using var connection = new MemoryConnection();
        using var file = new TcpFile(connection, new TcpLimits { IdleTimeout = TimeSpan.FromMilliseconds(40) });

        var act = () => file.ReadLine();

        act.Should().Throw<BasicRuntimeException>().Which.TypeCode.Should().Be(7107);
    }

    [Fact]
    public void TimesOutAnUnfinishedLine()
    {
        using var connection = new MemoryConnection();
        connection.Add("partial"u8.ToArray());
        using var file = new TcpFile(connection, new TcpLimits
        {
            LineTimeout = TimeSpan.FromMilliseconds(40),
            IdleTimeout = TimeSpan.FromSeconds(5),
        });

        var act = () => file.ReadLine();

        act.Should().Throw<BasicRuntimeException>().Which.TypeCode.Should().Be(7106);
    }

    [Fact]
    public void PollingTimesOutAnUnfinishedLine()
    {
        using var connection = new MemoryConnection();
        connection.Add("partial"u8.ToArray());
        using var file = new TcpFile(connection, new TcpLimits
        {
            LineTimeout = TimeSpan.FromMilliseconds(40),
            IdleTimeout = TimeSpan.FromSeconds(5),
        });

        file.LineReady().Should().BeFalse();
        Thread.Sleep(80);
        var act = () => file.LineReady();

        act.Should().Throw<BasicRuntimeException>().Which.TypeCode.Should().Be(7106);
    }

    [Fact]
    public void PollingTimesOutAnIdleConnection()
    {
        using var connection = new MemoryConnection();
        using var file = new TcpFile(connection, new TcpLimits { IdleTimeout = TimeSpan.FromMilliseconds(40) });

        file.LineReady().Should().BeFalse();
        Thread.Sleep(80);
        var act = () => file.LineReady();

        act.Should().Throw<BasicRuntimeException>().Which.TypeCode.Should().Be(7107);
    }

    private sealed class MemoryConnection : ITcpConnection
    {
        private readonly object _lock = new();
        private readonly Queue<byte[]> _chunks = new();
        private byte[]? _pending;
        private bool _closed;

        public List<byte> Written { get; } = [];
        public bool FailWrites { get; init; }

        public bool Connected
        {
            get { lock (_lock) return !_closed; }
        }

        public string PeerAddress => "203.0.113.10:4321";

        public bool DataAvailable
        {
            get { lock (_lock) return _pending is { Length: > 0 } || _chunks.Count > 0; }
        }

        public void Add(byte[] data)
        {
            lock (_lock)
            {
                _chunks.Enqueue(data);
                Monitor.PulseAll(_lock);
            }
        }

        public void Close()
        {
            lock (_lock)
            {
                _closed = true;
                Monitor.PulseAll(_lock);
            }
        }

        public int Read(byte[] buffer, int offset, int count, TimeSpan timeout)
        {
            lock (_lock)
            {
                var deadline = DateTime.UtcNow + timeout;
                while (true)
                {
                    if (_pending is { Length: > 0 })
                    {
                        var n = Math.Min(count, _pending.Length);
                        Array.Copy(_pending, 0, buffer, offset, n);
                        _pending = n == _pending.Length ? null : _pending[n..];
                        return n;
                    }
                    if (_chunks.Count > 0)
                    {
                        _pending = _chunks.Dequeue();
                        continue;
                    }
                    if (_closed) return 0;
                    if (timeout <= TimeSpan.Zero) return 0;
                    var remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero || !Monitor.Wait(_lock, remaining))
                        throw new TimeoutException();
                }
            }
        }

        public void Write(byte[] buffer, int offset, int count, TimeSpan timeout)
        {
            if (FailWrites) throw new TimeoutException();
            lock (_lock)
            {
                for (var i = 0; i < count; i++) Written.Add(buffer[offset + i]);
            }
        }

        public void Flush() { }

        public void Dispose() => Close();
    }
}
