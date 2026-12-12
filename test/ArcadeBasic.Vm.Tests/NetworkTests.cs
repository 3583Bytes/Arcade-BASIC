using System.Text;
using ArcadeBasic.Compiler;
using ArcadeBasic.Core;
using ArcadeBasic.Lexer;
using ArcadeBasic.Parser;
using ArcadeBasic.Runtime;
using ArcadeBasic.Sema;
using FluentAssertions;

namespace ArcadeBasic.Vm.Tests;

public class NetworkTests
{
    private static (string Output, int Exit, DiagnosticBag Diagnostics) Run(
        string source, ITcpProvider? tcp = null, TcpLimits? limits = null)
    {
        var file = new SourceFile("test.bas", source);
        var diags = new DiagnosticBag();
        var tokens = new BasicLexer(file, diags).Lex();
        var program = new BasicParser(tokens, file, diags).ParseProgram();
        var info = Analyzer.Analyze(program, diags);
        if (diags.HasErrors)
            return (string.Join("\n", diags.All.Select(d => d.Render(false))), 1, diags);

        var output = new StringWriter { NewLine = "\n" };
        var exit = new BasicVm(BasicCompiler.Compile(program, info), output, new StringReader(""),
            tcp: tcp, tcpLimits: limits).Run();
        return (output.ToString(), exit, diags);
    }

    [Fact]
    public void ListenDefaultsToLoopbackAndReportsThePort()
    {
        var provider = new FakeTcpProvider();
        var (output, exit, _) = Run("""
            L = TCPLISTEN(0)
            PRINT TCPPORT(L)
            CLOSE #L
            """, provider);

        exit.Should().Be(0);
        provider.LastBind.Should().Be("127.0.0.1");
        output.Should().Contain("45678");
        provider.Listener!.Disposed.Should().BeTrue();
    }

    [Fact]
    public void RemoteBindIsRefusedWithoutBothHostFlags()
    {
        var provider = new FakeTcpProvider { AllowRemote = false };
        var (output, exit, _) = Run("""
            L = TCPLISTEN(0, "0.0.0.0")
            IF L = 0 THEN PRINT TCPERROR$
            """, provider);

        exit.Should().Be(0);
        output.Should().Contain("remote bind refused");
        provider.Listener.Should().BeNull();
    }

    [Fact]
    public void RemoteBindIsAllowedWithBothHostFlags()
    {
        var provider = new FakeTcpProvider { AllowRemote = true, BehindProxy = true };
        var (output, exit, _) = Run("""
            L = TCPLISTEN(0, "0.0.0.0")
            PRINT TCPPORT(L)
            CLOSE #L
            """, provider);

        exit.Should().Be(0);
        provider.LastBind.Should().Be("0.0.0.0");
        output.Should().Contain("45678");
    }

    [Fact]
    public void ConnectReadsALineAndReportsThePeer()
    {
        var connection = new FakeConnection { PeerAddress = "198.51.100.7:99" };
        connection.Add("hello\r\n");
        var provider = new FakeTcpProvider { ConnectResult = connection };

        var (output, exit, _) = Run("""
            C = TCPCONNECT("example.test", 9)
            LINE INPUT #C: A$
            PRINT A$
            PRINT TCPADDRESS$(C)
            PRINT TCPREADY(C)
            PRINT TCPCONNECTED(C)
            CLOSE #C
            """, provider);

        exit.Should().Be(0);
        provider.LastHost.Should().Be("example.test");
        provider.LastConnectPort.Should().Be(9);
        output.Should().Contain("hello");
        output.Should().Contain("198.51.100.7:99");
        connection.Disposed.Should().BeTrue();
    }

    [Fact]
    public void ReadyAndConnectedReflectTheConnection()
    {
        var connection = new FakeConnection();
        connection.Add("line\n");
        var provider = new FakeTcpProvider { ConnectResult = connection };

        var (output, exit, _) = Run("""
            C = TCPCONNECT("127.0.0.1", 1)
            PRINT TCPREADY(C)
            PRINT TCPCONNECTED(C)
            LINE INPUT #C: A$
            PRINT A$
            PRINT TCPREADY(C)
            """, provider);

        exit.Should().Be(0);
        output.Should().Contain("-1");
        output.Should().Contain("line");
    }

    [Fact]
    public void PrintFileWritesCrLf()
    {
        var connection = new FakeConnection();
        var provider = new FakeTcpProvider { ConnectResult = connection };

        var (_, exit, _) = Run("""
            C = TCPCONNECT("127.0.0.1", 1)
            PRINT #C: "hi"
            CLOSE #C
            """, provider);

        exit.Should().Be(0);
        connection.WrittenText.Should().Be("hi\r\n");
    }

    [Fact]
    public void NullProviderReportsNoNetwork()
    {
        var (output, exit, _) = Run("""
            L = TCPLISTEN(0)
            PRINT TCPERROR$
            """);

        exit.Should().Be(0);
        output.Should().Contain("network is not available in this host");
    }

    [Fact]
    public void AcceptWithoutAClientReturnsZeroAndClearsTheError()
    {
        var provider = new FakeTcpProvider();
        var (output, exit, _) = Run("""
            L = TCPLISTEN(0)
            C = TCPACCEPT(L)
            PRINT C
            PRINT TCPERROR$
            """, provider);

        exit.Should().Be(0);
        output.Trim().Should().Be("0");
    }

    [Fact]
    public void WrongChannelTypeIsA71xxError()
    {
        var (output, exit, _) = Run("""
            WHEN EXCEPTION IN
              X = TCPPORT(99)
            USE
              PRINT EXTYPE; " "; EXTEXT$
            END WHEN
            """);

        exit.Should().Be(0);
        output.Should().Contain("7101");
    }

    [Fact]
    public void FailedConnectSetsTcpError()
    {
        var provider = new FakeTcpProvider { ConnectError = "no route" };
        var (output, exit, _) = Run("""
            C = TCPCONNECT("example.test", 9)
            PRINT C
            PRINT TCPERROR$
            """, provider);

        exit.Should().Be(0);
        output.Should().Contain("no route");
    }

    private sealed class FakeTcpProvider : ITcpProvider
    {
        private int _nextPort = 45678;

        public bool AllowRemote { get; init; }
        public bool BehindProxy { get; init; }
        public string? LastBind { get; private set; }
        public int LastConnectPort { get; private set; }
        public string? LastHost { get; private set; }
        public FakeListener? Listener { get; private set; }
        public FakeConnection? ConnectResult { get; init; }
        public string? ConnectError { get; init; }

        public IReadOnlyList<int> ListeningPorts => Listener is null ? [] : [Listener.Port];

        public ITcpListener? Listen(string address, int port, out string? error)
        {
            LastBind = address;
            if (!IsLoopback(address) && !(AllowRemote && BehindProxy))
            {
                error = "remote bind refused: use serve --allow-remote --behind-proxy";
                return null;
            }
            error = null;
            Listener = new FakeListener(port == 0 ? _nextPort++ : port);
            return Listener;
        }

        public ITcpConnection? Connect(string host, int port, out string? error)
        {
            LastHost = host;
            LastConnectPort = port;
            error = ConnectError;
            return ConnectResult;
        }

        public void Dispose() { }

        private static bool IsLoopback(string address) =>
            address is "127.0.0.1" or "localhost" or "::1";
    }

    private sealed class FakeListener : ITcpListener
    {
        private readonly Queue<FakeConnection> _pending = new();

        public FakeListener(int port) => Port = port;

        public int Port { get; }
        public bool Disposed { get; private set; }

        public ITcpConnection? Accept(out string? error)
        {
            error = null;
            return _pending.Count > 0 ? _pending.Dequeue() : null;
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeConnection : ITcpConnection
    {
        private readonly Queue<byte> _bytes = new();

        public string PeerAddress { get; init; } = "127.0.0.1:1234";
        public bool Disposed { get; private set; }
        public bool Connected => !Disposed && !EndOfStream;
        public bool DataAvailable => _bytes.Count > 0;
        public bool EndOfStream { get; private set; }
        public string WrittenText => Encoding.UTF8.GetString(_written.ToArray());

        private readonly List<byte> _written = [];

        public void Add(string text)
        {
            foreach (var b in Encoding.UTF8.GetBytes(text)) _bytes.Enqueue(b);
        }

        public int Read(byte[] buffer, int offset, int count, TimeSpan timeout)
        {
            if (_bytes.Count == 0)
            {
                if (EndOfStream || Disposed) return 0;
                if (timeout > TimeSpan.Zero) throw new TimeoutException();
                return 0;
            }
            var n = Math.Min(count, _bytes.Count);
            for (var i = 0; i < n; i++) buffer[offset + i] = _bytes.Dequeue();
            return n;
        }

        public void Write(byte[] buffer, int offset, int count, TimeSpan timeout)
        {
            for (var i = 0; i < count; i++) _written.Add(buffer[offset + i]);
        }

        public void Flush() { }

        public void Dispose() => Disposed = true;
    }
}
