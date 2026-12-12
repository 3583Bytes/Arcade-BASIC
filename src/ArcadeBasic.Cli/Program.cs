using ArcadeBasic.Bytecode;
using ArcadeBasic.Cli;
using ArcadeBasic.Cli.Audio;
using ArcadeBasic.Compiler;
using ArcadeBasic.Core;
using ArcadeBasic.Lexer;
using ArcadeBasic.Parser;
using ArcadeBasic.Runtime;
using ArcadeBasic.Sema;
using ArcadeBasic.Vm;
using Singulink.Numerics;

// Phase 10: if this binary has a bundled bytecode payload, run it directly
// without consulting argv (the user invoked the compiled BASIC program, not
// the CLI). Sub-commands of the CLI still work in the unbundled stub.
{
    var selfPath = Environment.ProcessPath;
    if (!string.IsNullOrEmpty(selfPath))
    {
        var payload = EmbeddedPayload.TryRead(selfPath);
        if (payload is not null)
        {
            var policy = ReadEmbeddedTcpPolicy(out var policyError);
            if (policy is null)
            {
                Console.Error.WriteLine($"error: {policyError}");
                return 2;
            }
            try
            {
                var compiled = BytecodeSerializer.Deserialize(payload);
                var limits = TcpLimits.Default;
                using var tcp = new DotNetTcpProvider(limits, policy.Value.AllowRemote, policy.Value.BehindProxy,
                    Console.Error.WriteLine);
                return RunWithConsoleGraphics((input, gfx, kb) =>
                    new BasicVm(compiled, Console.Out, input, gfx, kb, tcp: tcp, tcpLimits: limits).Run());
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"bundled program failed to load: {ex.Message}");
                return 1;
            }
        }
    }
}

return Run(args);

static int Run(string[] args)
{
    if (args.Length == 0)
    {
        PrintUsage();
        return 0;
    }

    return args[0] switch
    {
        "--version" or "-v" => PrintVersion(),
        "--bigdecimal-spike" => RunBigDecimalSpike(),
        "lex" => RunLex(args.AsSpan(1)),
        "parse" => RunParse(args.AsSpan(1)),
        "analyze" => RunAnalyze(args.AsSpan(1)),
        "run" => RunProgram(args.AsSpan(1)),
        "serve" => Serve(args.AsSpan(1)),
        "vm" => RunProgram(args.AsSpan(1)),   // its old name, from when run had its own engine
        "build" => RunBuild(args.AsSpan(1)),
        "repl" => new BasicRepl().Run(),
        "--help" or "-h" => PrintUsage(),
        _ => UnknownCommand(args[0]),
    };
}

static int PrintVersion()
{
    // The build's version (Directory.Build.props, or the release's tag), and the SDK adds
    // "+<commit>" when it knows it.
    var version = System.Reflection.CustomAttributeExtensions
        .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Bundles).Assembly)?.InformationalVersion ?? "";
    var plus = version.IndexOf('+');
    Console.WriteLine(plus < 0
        ? $"arcade-basic {version}"
        : $"arcade-basic {version[..plus]} ({version.Substring(plus + 1, Math.Min(7, version.Length - plus - 1))})");
    return 0;
}

static int PrintUsage()
{
    Console.WriteLine("""
        usage: arcade-basic <command> [args]

        commands:
          lex <file>            Run the lexer over <file> and print the token stream.
          parse <file>          Lex + parse <file> and pretty-print the AST.
          analyze <file>        Lex + parse + analyze; print symbol summary.
          run <file>            Compile <file> and run it (vm does the same). A program that
                                draws opens in a window (the desktop player, arcade-player,
                                next to arcade-basic, or --player <path>), its files the
                                ones in this folder; --terminal draws in the terminal.
          serve <file>          Run a terminal server. It listens on loopback by default.
            --web [port]          Open the local browser terminal (default 8090).
            --allow-remote        Allow a non-loopback bind; needs --behind-proxy.
            --behind-proxy        A TLS proxy is in front; no TLS is built in yet.
          build <file> [-o <out>]  Compile to a self-contained binary that bundles the VM.
            --desktop             ... a desktop app instead: the program in a window
                                  (needs the desktop player, arcade-player; --player <path>;
                                  --icon <file>: a PNG, or an .icns or .ico for Mac or Windows)
          repl                  Start an interactive Arcade BASIC session.
          --version             Print version info.
          --bigdecimal-spike    Run the BigDecimal smoke test.
          --help                Print this help.
        """);
    return 0;
}

static int UnknownCommand(string cmd)
{
    Console.Error.WriteLine($"unknown command: {cmd}");
    PrintUsage();
    return 2;
}

static int RunLex(ReadOnlySpan<string> args)
{
    if (args.Length != 1)
    {
        Console.Error.WriteLine("usage: arcade-basic lex <file>");
        return 2;
    }

    var path = args[0];
    if (!File.Exists(path))
    {
        Console.Error.WriteLine($"file not found: {path}");
        return 1;
    }

    var content = File.ReadAllText(path);
    var file = new SourceFile(path, content);
    var diags = new DiagnosticBag();
    var lexer = new BasicLexer(file, diags);
    var tokens = lexer.Lex();

    var useColor = !Console.IsErrorRedirected;
    foreach (var diag in diags.All)
    {
        Console.Error.Write(diag.Render(useColor));
    }

    foreach (var tok in tokens)
    {
        var (line, col) = tok.Span.StartPosition.LineCol;
        var displayText = tok.Text
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
        Console.WriteLine($"{line,4}:{col,-3}  {tok.Kind,-22}  {displayText}");
    }

    return diags.HasErrors ? 1 : 0;
}

static int RunParse(ReadOnlySpan<string> args)
{
    if (args.Length != 1)
    {
        Console.Error.WriteLine("usage: arcade-basic parse <file>");
        return 2;
    }

    var path = args[0];
    if (!File.Exists(path))
    {
        Console.Error.WriteLine($"file not found: {path}");
        return 1;
    }

    var content = File.ReadAllText(path);
    var file = new SourceFile(path, content);
    var diags = new DiagnosticBag();
    var tokens = new BasicLexer(file, diags).Lex();
    var program = new BasicParser(tokens, file, diags).ParseProgram();

    var useColor = !Console.IsErrorRedirected;
    foreach (var diag in diags.All)
    {
        Console.Error.Write(diag.Render(useColor));
    }

    Console.Write(AstPrinter.Print(program));

    return diags.HasErrors ? 1 : 0;
}

static int RunBuild(ReadOnlySpan<string> args)
{
    const string usage = "usage: arcade-basic build <source> [-o <output>] [--desktop [--player <arcade-player>] [--icon <file>]]";
    string? source = null;
    string? output = null;
    string? player = null;
    string? icon = null;
    var desktop = false;
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "-o" && i + 1 < args.Length) { output = args[i + 1]; i++; }
        else if (args[i] == "--desktop") desktop = true;
        else if (args[i] == "--player" && i + 1 < args.Length) { player = args[i + 1]; desktop = true; i++; }
        else if (args[i] == "--icon" && i + 1 < args.Length) { icon = args[i + 1]; desktop = true; i++; }
        else if (source is null) source = args[i];
        else { Console.Error.WriteLine(usage); return 2; }
    }
    if (source is null)
    {
        Console.Error.WriteLine(usage);
        return 2;
    }
    if (!File.Exists(source))
    {
        Console.Error.WriteLine($"file not found: {source}");
        return 1;
    }

    // Lex + parse (with its libraries) + sema + compile to bytecode.
    var diags = new DiagnosticBag();
    var program = LoadProgram(source, diags);
    var info = Analyzer.Analyze(program, diags);

    var useColor = !Console.IsErrorRedirected;
    foreach (var diag in diags.All) Console.Error.Write(diag.Render(useColor));
    if (diags.HasErrors) return 1;

    ArcadeBasic.Bytecode.Program compiled;
    try
    {
        compiled = BasicCompiler.Compile(program, info);
    }
    catch (BasicCompiler.UnsupportedFeatureException ex)
    {
        Console.Error.WriteLine($"build error: {ex.Message}");
        return 1;
    }

    var payload = BytecodeSerializer.Serialize(compiled);
    if (desktop) return BuildDesktop(source, output, payload, player, icon);

    output ??= Path.ChangeExtension(source, null) ?? "a.out";
    if (string.IsNullOrEmpty(output) || output == source) output = "a.out";

    // Locate the running CLI binary; we use it as the VM stub.
    var stubPath = Environment.ProcessPath;
    if (string.IsNullOrEmpty(stubPath) || !File.Exists(stubPath))
    {
        Console.Error.WriteLine("build error: cannot locate the running CLI binary to use as a stub");
        return 1;
    }

    Bundles.WriteWithProgram(stubPath, output, payload);
    Console.WriteLine($"wrote {output} ({new FileInfo(output).Length:N0} bytes, payload {payload.Length:N0} bytes)");
    return 0;
}

/// <summary>`build --desktop`: the program in the desktop player (desktop/player), a window
/// showing just the program (see <see cref="Bundles"/>), with the icon given, if one is. The
/// player is the one given, else `arcade-player` next to this CLI.</summary>
static int BuildDesktop(string source, string? output, byte[] payload, string? player, string? icon)
{
    player = FindPlayer(player) ?? player;
    if (player is null || !File.Exists(player))
    {
        Console.Error.WriteLine(player is null
            ? "build error: no desktop player (arcade-player) next to arcade-basic; name one with --player <path>"
            : $"build error: no desktop player at {player}");
        return 1;
    }
    try
    {
        if (icon is not null && !File.Exists(icon))
        {
            Console.Error.WriteLine($"build error: no icon at {icon}");
            return 1;
        }
        var written = Bundles.WriteDesktopApp(player, output, Path.GetFileNameWithoutExtension(source), payload, icon);
        Console.WriteLine($"wrote {written} (program {payload.Length:N0} bytes)");
        if (Bundles.OsOf(player) == Bundles.Os.MacOS && OperatingSystem.IsMacOS()) SignAdHoc(written);
        return 0;
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine($"build error: {ex.Message}");
        return 1;
    }
}

/// <summary>Sign a Mac app ad hoc, so its signature covers its Info.plist and its program:
/// a copy downloaded elsewhere then opens once allowed (System Settings → Privacy &amp;
/// Security), where one signed by the linker alone is "damaged". The IDE's Export signs its
/// Mac apps the same way, itself (wwwroot/macsign.js).</summary>
static void SignAdHoc(string app)
{
    try
    {
        using var codesign = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("codesign", ["--force", "--sign", "-", app])
        {
            RedirectStandardError = true,
        })!;
        var error = codesign.StandardError.ReadToEnd();
        codesign.WaitForExit();
        if (codesign.ExitCode != 0) Console.Error.WriteLine($"note: couldn't sign {app}: {error.Trim()}");
    }
    catch (System.ComponentModel.Win32Exception)
    {
        Console.Error.WriteLine($"note: couldn't sign {app} (no codesign); it runs here, but a copy downloaded elsewhere won't open");
    }
}

static int RunAnalyze(ReadOnlySpan<string> args)

{
    if (args.Length != 1)
    {
        Console.Error.WriteLine("usage: arcade-basic analyze <file>");
        return 2;
    }

    var path = args[0];
    if (!File.Exists(path))
    {
        Console.Error.WriteLine($"file not found: {path}");
        return 1;
    }

    var diags = new DiagnosticBag();
    var program = LoadProgram(path, diags);
    var info = Analyzer.Analyze(program, diags);

    var useColor = !Console.IsErrorRedirected;
    foreach (var diag in diags.All)
    {
        Console.Error.Write(diag.Render(useColor));
    }

    Console.WriteLine($"Program scope ({info.ProgramScope.FrameSize} slots):");
    foreach (var (key, sym) in info.ProgramScope.Symbols.OrderBy(kv => kv.Key))
    {
        if (sym is BuiltinSymbol or ConstantSymbol) continue;
        Console.WriteLine($"  {key,-20}  {sym.GetType().Name}");
    }

    Console.WriteLine();
    Console.WriteLine($"DATA pool: {info.DataPool.Count} item(s)");
    foreach (var item in info.DataPool)
    {
        Console.WriteLine($"  {(item.IsString ? "string" : "number"),-7}  {item.Text}");
    }

    Console.WriteLine();
    Console.WriteLine($"Line labels: {info.LineLabels.Count}");
    foreach (var (lbl, stmt) in info.LineLabels.OrderBy(kv => kv.Key))
    {
        Console.WriteLine($"  {lbl,5}  {stmt.GetType().Name}");
    }

    return diags.HasErrors ? 1 : 0;
}

static int Serve(ReadOnlySpan<string> args)
{
    const string usage = "usage: arcade-basic serve <file> [--web [port]] [--allow-remote] [--behind-proxy]";
    string? source = null;
    var web = false;
    var webPort = 8090;
    var allowRemote = false;
    var behindProxy = false;

    for (var i = 0; i < args.Length; i++)
    {
        var arg = args[i];
        if (arg == "--help" || arg == "-h") { Console.WriteLine(usage); return 0; }
        if (arg == "--web")
        {
            web = true;
            if (i + 1 < args.Length && int.TryParse(args[i + 1], out var parsed)) { webPort = parsed; i++; }
            continue;
        }
        if (arg.StartsWith("--web=", StringComparison.Ordinal))
        {
            web = true;
            if (!int.TryParse(arg[6..], out webPort)) { Console.Error.WriteLine(usage); return 2; }
            continue;
        }
        if (arg == "--allow-remote") { allowRemote = true; continue; }
        if (arg == "--behind-proxy") { behindProxy = true; continue; }
        if (arg.StartsWith('-')) { Console.Error.WriteLine(usage); return 2; }
        if (source is not null) { Console.Error.WriteLine(usage); return 2; }
        source = arg;
    }

    if (source is null)
    {
        Console.Error.WriteLine(usage);
        return 2;
    }
    if (webPort is < 0 or > 65535)
    {
        Console.Error.WriteLine("web terminal port must be 0..65535");
        return 2;
    }
    if (allowRemote && !behindProxy)
    {
        Console.Error.WriteLine("error: --allow-remote needs --behind-proxy: built-in TLS is not available yet.");
        Console.Error.WriteLine("Put a TLS proxy in front, then pass both flags.");
        return 2;
    }
    if (!File.Exists(source))
    {
        Console.Error.WriteLine($"file not found: {source}");
        return 1;
    }

    var diags = new DiagnosticBag();
    var program = LoadProgram(source, diags);
    var info = Analyzer.Analyze(program, diags);
    var useColor = !Console.IsErrorRedirected;
    foreach (var diag in diags.All) Console.Error.Write(diag.Render(useColor));
    if (diags.HasErrors) return 1;

    ArcadeBasic.Bytecode.Program compiled;
    try
    {
        compiled = BasicCompiler.Compile(program, info);
    }
    catch (BasicCompiler.UnsupportedFeatureException ex)
    {
        Console.Error.WriteLine($"compile error: {ex.Message}");
        return 1;
    }

    var limits = TcpLimits.Default;
    using var tcp = new DotNetTcpProvider(limits, allowRemote, behindProxy, Console.Error.WriteLine);
    WebTerminal? terminal = null;
    if (web)
    {
        try
        {
            terminal = new WebTerminal(tcp, webPort, Console.Error.WriteLine);
            terminal.Start();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"web terminal failed: {ex.Message}");
            terminal?.Dispose();
            return 1;
        }
        Console.WriteLine($"web terminal: {terminal.Url}");
    }

    Console.WriteLine($"serving {source}; press Ctrl+C to stop.");
    using var stop = new CancellationTokenSource();
    ConsoleCancelEventHandler onCancel = (_, e) =>
    {
        e.Cancel = true;
        stop.Cancel();
        tcp.Dispose();
        terminal?.Dispose();
    };
    Console.CancelKeyPress += onCancel;
    try
    {
        var vmTask = Task.Run(() => RunWithConsoleGraphics((input, gfx, kb) =>
            new BasicVm(compiled, Console.Out, input, gfx, kb, tcp: tcp, tcpLimits: limits).Run()));
        try
        {
            while (!vmTask.Wait(250))
            {
                if (stop.IsCancellationRequested) return 130;
            }
            return vmTask.Result;
        }
        catch (AggregateException ex)
        {
            if (stop.IsCancellationRequested) return 130;
            Console.Error.WriteLine("serve error: " + (ex.InnerException?.Message ?? ex.Message));
            return 1;
        }
    }
    finally
    {
        Console.CancelKeyPress -= onCancel;
        terminal?.Dispose();
    }
}

static int RunProgram(ReadOnlySpan<string> args)
{
    var files = ParseRenderOptions(args, out var svgPath, out var wavPath, out var screen, out var player);
    if (files.Count < 1)
    {
        Console.Error.WriteLine("usage: arcade-basic run <main-file> [module-file ...] [--svg <out.svg>] [--wav <out.wav>] [--window | --terminal] [--player <arcade-player>]");
        return 2;
    }

    foreach (var path in files)
    {
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"file not found: {path}");
            return 1;
        }
    }

    // The main file with its libraries (LIBRARY), and any module files named after it,
    // whose statements go first — so their modules are set up before the main program.
    var diags = new DiagnosticBag();
    var mainProgram = LoadProgram(files[0], diags);
    var allStatements = new List<ArcadeBasic.Parser.Ast.Stmt>();
    foreach (var path in files.Skip(1))
    {
        var file = new SourceFile(path, File.ReadAllText(path));
        var parser = new BasicParser(new BasicLexer(file, diags).Lex(), file, diags, name =>
        {
            var dataFile = Path.IsPathRooted(name) ? name : Path.Combine(Path.GetDirectoryName(file.Path) ?? "", name);
            return File.Exists(dataFile) ? new SourceFile(dataFile, File.ReadAllText(dataFile)) : null;
        });
        allStatements.AddRange(parser.ParseProgram().Statements);
    }
    allStatements.AddRange(mainProgram.Statements);

    var combined = new ArcadeBasic.Parser.Ast.Program(mainProgram.Span, allStatements);
    var info = Analyzer.Analyze(combined, diags);

    var useColor = !Console.IsErrorRedirected;
    foreach (var diag in diags.All)
    {
        Console.Error.Write(diag.Render(useColor));
    }
    if (diags.HasErrors) return 1;

    ArcadeBasic.Bytecode.Program compiled;
    try
    {
        compiled = BasicCompiler.Compile(combined, info);
    }
    catch (BasicCompiler.UnsupportedFeatureException ex)
    {
        // Reached only by programs that survive sema but then break one of the
        // compiler's own rules (a bug to report, rather than the program's fault).
        Console.Error.WriteLine($"compile error: {ex.Message}");
        return 1;
    }

    // A program that draws opens in a window, the desktop player's, when someone's at this
    // terminal (or --window asks) and there's a player. Without one it draws here.
    if (svgPath is null && wavPath is null && screen != Screen.Terminal
        && (screen == Screen.Window || info.Draws && !Console.IsInputRedirected && !Console.IsOutputRedirected))
    {
        if (FindPlayer(player) is { } found) return RunInWindow(found, compiled, files[0]);
        if (screen == Screen.Window)
        {
            Console.Error.WriteLine(player is null
                ? "no desktop player (arcade-player) next to arcade-basic; name one with --player <path>"
                : $"no desktop player at {player}");
            return 1;
        }
        Console.Error.WriteLine("note: no desktop player (arcade-player) next to arcade-basic, so this draws in the terminal");
    }

    var (audio, wav) = MakeAudio(wavPath);
    var tcpLimits = TcpLimits.Default;
    using var tcp = new DotNetTcpProvider(tcpLimits, allowRemote: false, behindProxy: false, Console.Error.WriteLine);
    try
    {
        if (svgPath is not null)
        {
            var svg = new SvgGraphicsDevice();
            var exit = new BasicVm(compiled, Console.Out, Console.In, svg, null, audio, tcp: tcp, tcpLimits: tcpLimits).Run();
            File.WriteAllText(svgPath, svg.ToSvg());
            Console.Error.WriteLine($"wrote {svgPath}");
            return exit;
        }
        return RunWithConsoleGraphics((input, gfx, kb) =>
            new BasicVm(compiled, Console.Out, input, gfx, kb, audio, tcp: tcp, tcpLimits: tcpLimits).Run());
    }
    finally
    {
        (audio as IDisposable)?.Dispose();   // drain + close any real-time sink
        WriteWav(wavPath, wav);
    }
}

/// <summary>Choose the audio backend: a WAV recorder when <c>--wav</c> is given,
/// otherwise real-time playback on an interactive terminal (silent — no device —
/// when output is piped/redirected, mirroring the graphics backend).</summary>
static (IAudioDevice? audio, WavAudioDevice? wav) MakeAudio(string? wavPath)
{
    if (wavPath is not null) { var w = new WavAudioDevice(); return (w, w); }
    if (!Console.IsOutputRedirected)
        return (new RealtimeAudioDevice(() => PcmSinks.CreateDefault(AudioWarn), AudioWarn), null);
    return (null, null);
}

/// <summary>Surface a non-fatal audio failure (no device, backend init failure, a
/// mid-run write error) as a one-line stderr note so a silent run is explainable
/// rather than mysterious. Audio is best-effort — this never aborts the program.</summary>
static void AudioWarn(string message, Exception? error)
    => Console.Error.WriteLine(error is null ? $"audio: {message}" : $"audio: {message} ({error.Message})");

/// <summary>Write the rendered WAV to <paramref name="path"/> if a --wav device was used.</summary>
static void WriteWav(string? path, WavAudioDevice? audio)
{
    if (path is null || audio is null) return;
    File.WriteAllBytes(path, audio.ToBytes());
    Console.Error.WriteLine($"wrote {path}");
}

/// <summary>Run an engine with terminal graphics when stdout/stdin are an
/// interactive terminal: a presenting reader shows each frame before input, and
/// the terminal is always restored afterward. Falls back to the no-op device
/// (today's behaviour) when not interactive.</summary>
static int RunWithConsoleGraphics(Func<TextReader, IGraphicsDevice?, IKeyboard?, int> run)
{
    var device = ConsoleGraphics.TryCreate();
    // A console device means an interactive terminal, so INKEY$ gets a live
    // keyboard too (works even for a text-mode game that draws nothing).
    IKeyboard? keyboard = device is null ? null : new ConsoleKeyboard(device);
    TextReader input = device is null ? Console.In : new PresentingTextReader(Console.In, device);
    try
    {
        return run(input, device, keyboard);
    }
    finally
    {
        ConsoleGraphics.Finish(device, input, keyboard);
    }
}

/// <summary>Run <paramref name="compiled"/> in the desktop player's window (desktop/player):
/// its files are the ones in this folder, and what it prints, and an error it ends with,
/// come back to this terminal. The player's exit code is the program's.</summary>
static int RunInWindow(string player, ArcadeBasic.Bytecode.Program compiled, string source)
{
    var program = Path.Combine(Path.GetTempPath(), $"arcade-basic-{Environment.ProcessId}.bin");
    File.WriteAllBytes(program, BytecodeSerializer.Serialize(compiled));
    // Ctrl+C stops the player (it has the terminal too); this waits for it, then tidies up.
    ConsoleCancelEventHandler stay = (_, e) => e.Cancel = true;
    Console.CancelKeyPress += stay;
    try
    {
        using var window = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(player)
        {
            ArgumentList = { program, "--folder", Directory.GetCurrentDirectory(), "--title", Path.GetFileNameWithoutExtension(source) },
            UseShellExecute = false,
        })!;
        window.WaitForExit();
        return window.ExitCode;
    }
    catch (System.ComponentModel.Win32Exception ex)
    {
        Console.Error.WriteLine($"couldn't start the desktop player ({player}): {ex.Message}");
        return 1;
    }
    finally
    {
        Console.CancelKeyPress -= stay;
        File.Delete(program);
    }
}

/// <summary>The desktop player: <paramref name="given"/> if it's there, else `arcade-player`
/// next to this CLI, if that is.</summary>
static string? FindPlayer(string? given)
{
    if (given is not null) return File.Exists(given) ? given : null;
    var here = Path.GetDirectoryName(Environment.ProcessPath) ?? ".";
    return new[] { "arcade-player", "arcade-player.exe" }.Select(n => Path.Combine(here, n)).FirstOrDefault(File.Exists);
}

/// <summary>Extract the optional "--svg &lt;path&gt;" and "--wav &lt;path&gt;" output
/// options, where to draw ("--window", "--terminal") and "--player &lt;path&gt;",
/// returning the remaining (file) arguments.</summary>
static List<string> ParseRenderOptions(ReadOnlySpan<string> args, out string? svgPath, out string? wavPath, out Screen screen, out string? player)
{
    svgPath = null;
    wavPath = null;
    screen = Screen.Auto;
    player = null;
    var rest = new List<string>();
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--svg" && i + 1 < args.Length) { svgPath = args[++i]; }
        else if (args[i] == "--wav" && i + 1 < args.Length) { wavPath = args[++i]; }
        else if (args[i] == "--window") screen = Screen.Window;
        else if (args[i] == "--terminal") screen = Screen.Terminal;
        else if (args[i] == "--player" && i + 1 < args.Length) { player = args[++i]; screen = Screen.Window; }
        else rest.Add(args[i]);
    }
    return rest;
}

static int RunBigDecimalSpike()
{
    var failures = 0;
    void Check(string label, bool ok)
    {
        Console.WriteLine($"  [{(ok ? "ok" : "FAIL")}] {label}");
        if (!ok) failures++;
    }

    Console.WriteLine("BigDecimal spike:");

    var a = BigDecimal.Parse("1.1");
    var b = BigDecimal.Parse("2.2");
    Check("1.1 + 2.2 == 3.3 exactly", (a + b) == BigDecimal.Parse("3.3"));

    var third = BigDecimal.Divide(BigDecimal.One, BigDecimal.Parse("3"), 10, RoundingMode.MidpointToEven);
    Check("1/3 to 10 digits = 0.3333333333", third == BigDecimal.Parse("0.3333333333"));

    var halfEven1 = BigDecimal.Round(BigDecimal.Parse("0.5"), 0, RoundingMode.MidpointToEven);
    Check("0.5 -> 0 (banker's rounding to even)", halfEven1 == BigDecimal.Zero);

    var halfEven2 = BigDecimal.Round(BigDecimal.Parse("1.5"), 0, RoundingMode.MidpointToEven);
    Check("1.5 -> 2 (banker's rounding to even)", halfEven2 == BigDecimal.Parse("2"));

    var halfUp = BigDecimal.Round(BigDecimal.Parse("0.5"), 0, RoundingMode.MidpointAwayFromZero);
    Check("0.5 -> 1 (half away from zero)", halfUp == BigDecimal.One);

    var big = BigDecimal.Parse("123456789012345678901234567890");
    Check("very large value parses + roundtrips", big.ToString() == "123456789012345678901234567890");

    var verySmall = BigDecimal.Parse("0.000000000000000000001");
    Check("very small value parses + roundtrips", verySmall.ToString() == "0.000000000000000000001");

    Console.WriteLine(failures == 0 ? "spike: PASS" : $"spike: FAIL ({failures} failures)");
    return failures == 0 ? 0 : 1;
}

/// <summary>The bundled binary's inbound policy: both environment variables must agree.
/// A bundled binary has no serve subcommand and no web terminal.</summary>
static (bool AllowRemote, bool BehindProxy)? ReadEmbeddedTcpPolicy(out string? error)
{
    error = null;
    var allow = ReadEmbeddedFlag("ARCADE_ALLOW_REMOTE", out var badAllow);
    var behind = ReadEmbeddedFlag("ARCADE_BEHIND_PROXY", out var badBehind);
    if (badAllow || badBehind)
    {
        error = "ARCADE_ALLOW_REMOTE and ARCADE_BEHIND_PROXY must be 0/1, true/false, yes/no or on/off";
        return null;
    }
    if (allow != behind)
    {
        error = "ARCADE_ALLOW_REMOTE and ARCADE_BEHIND_PROXY must be set together: built-in TLS is not available yet";
        return null;
    }
    return (allow, behind);
}

static bool ReadEmbeddedFlag(string name, out bool invalid)
{
    invalid = false;
    var value = Environment.GetEnvironmentVariable(name)?.Trim().ToLowerInvariant();
    switch (value)
    {
        case null or "" or "0" or "false" or "no" or "off":
            return false;
        case "1" or "true" or "yes" or "on":
            return true;
        default:
            invalid = true;
            return false;
    }
}

/// <summary>A program and the libraries its LIBRARY statements name (and theirs), each found
/// in the folder of the file that names it.</summary>
static ArcadeBasic.Parser.Ast.Program LoadProgram(string path, DiagnosticBag diags) =>
    ProgramLoader.Load(new SourceFile(path, File.ReadAllText(path)), (name, from) =>
    {
        var library = Path.IsPathRooted(name) ? name : Path.Combine(Path.GetDirectoryName(from.Path) ?? "", name);
        return File.Exists(library) ? new SourceFile(library, File.ReadAllText(library)) : null;
    }, diags);

/// <summary>Where <c>run</c> draws: in a window if it can (a program that draws, at a
/// terminal), or as --window or --terminal says.</summary>
internal enum Screen { Auto, Window, Terminal }
