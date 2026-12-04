using FluentAssertions;
using ArcadeBasic.Core;
using ArcadeBasic.Compiler;
using ArcadeBasic.Lexer;
using ArcadeBasic.Parser;
using ArcadeBasic.Sema;

namespace ArcadeBasic.Vm.Tests;

/// <summary>DATA FILE "name": a data file's DATA items join the program's pool at that point,
/// and ProgramLoader finds it next to the file that names it.</summary>
public class DataFileTests : IDisposable
{
    private readonly string _tmpDir = Path.Combine(Path.GetTempPath(), "fb-data-" + Guid.NewGuid().ToString("N"));

    public DataFileTests() => Directory.CreateDirectory(_tmpDir);

    public void Dispose()
    {
        try { Directory.Delete(_tmpDir, recursive: true); } catch { /* best effort */ }
    }

    private static (string Output, int Exit) Run(string source, Func<string, SourceFile?> openData)
    {
        var file = new SourceFile("test.bas", source);
        var diags = new DiagnosticBag();
        var program = new BasicParser(new BasicLexer(file, diags).Lex(), file, diags, openData).ParseProgram();
        var info = Analyzer.Analyze(program, diags);
        if (diags.HasErrors) return (string.Join("\n", diags.All.Select(d => d.Render(false))), 1);
        var output = new StringWriter { NewLine = "\n" };
        var exit = new BasicVm(BasicCompiler.Compile(program, info), output, new StringReader("")).Run();
        return (output.ToString(), exit);
    }

    [Fact]
    public void DataFileItemsAreReadInOrder()
    {
        var resource = new SourceFile("res.pic", "! picture\nDATA \"0202\"\nDATA 7, 8\n");
        var (output, exit) = Run("DATA FILE \"res.pic\"\nREAD A$, B, C\nPRINT A$; B + C",
            name => name == "res.pic" ? resource : null);
        exit.Should().Be(0);
        output.Trim().Should().Be("0202 15");
    }

    [Fact]
    public void ProgramLoaderFindsTheDataFileNextToTheFileThatNamesIt()
    {
        Directory.CreateDirectory(Path.Combine(_tmpDir, "resources"));
        File.WriteAllText(Path.Combine(_tmpDir, "resources", "text.pic"), "! row\nDATA \"hello\"\n");
        var mainPath = Path.Combine(_tmpDir, "main.bas");
        const string source = "DATA FILE \"resources/text.pic\"\nREAD A$\nPRINT A$\n";
        File.WriteAllText(mainPath, source);

        var diags = new DiagnosticBag();
        var program = ProgramLoader.Load(new SourceFile(mainPath, source), (name, from) =>
        {
            var path = Path.IsPathRooted(name) ? name : Path.Combine(Path.GetDirectoryName(from.Path) ?? "", name);
            return File.Exists(path) ? new SourceFile(path, File.ReadAllText(path)) : null;
        }, diags);
        var info = Analyzer.Analyze(program, diags);
        diags.HasErrors.Should().BeFalse();

        var output = new StringWriter { NewLine = "\n" };
        new BasicVm(BasicCompiler.Compile(program, info), output, new StringReader("")).Run();
        output.ToString().Trim().Should().Be("hello");
    }

    [Fact]
    public void AMissingDataFileIsReportedAndTheProgramDoesNotRun()
    {
        var (output, exit) = Run("DATA FILE \"nope.pic\"\nPRINT 1", _ => null);
        exit.Should().Be(1);
        output.Should().Contain(BasicParser.ErrDataFileNotFound);
    }
}
