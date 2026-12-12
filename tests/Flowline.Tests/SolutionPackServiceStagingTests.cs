using FluentAssertions;
using Flowline.Core;
using Flowline.Core.Config;
using Flowline.Core.Solutions;
using Flowline.Diagnostics;
using Flowline.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Spectre.Console.Testing;

namespace Flowline.Tests;

// Packing reads the committed solution, not the folder on disk: these run against a real temp git repo.
public class SolutionPackServiceStagingTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), $"PackStaging_{Guid.NewGuid():N}");
    readonly List<string> _staged = [];
    string SolutionFolder => Path.Combine(_root, "Solution");
    string Src => Path.Combine(SolutionFolder, "src");

    public SolutionPackServiceStagingTests()
    {
        Directory.CreateDirectory(_root);
        RunGit("init");
        RunGit("config", "user.email", "test@example.com");
        RunGit("config", "user.name", "Test");
        Write("Solution/src/Other/Solution.xml", "<ImportExportXml />");
    }

    public void Dispose()
    {
        foreach (var dir in _staged.Where(Directory.Exists))
            Directory.Delete(dir, recursive: true);
        foreach (var f in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
        {
            try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
        }
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task StageTrackedSolution_LeavesIgnoredFileInSlotFolderOut()
    {
        Write("Solution/src/PluginAssemblies/ContosoPlugins-1/ContosoPlugins.dll", "committed");
        Write("Solution/src/PluginAssemblies/ContosoPlugins-1/ContosoPlugins.dll.data.xml", AssemblyDataXml("Contoso.Plugins"));
        Write(".gitignore", "*.pdb\n");
        Commit();
        Write("Solution/src/PluginAssemblies/ContosoPlugins-1/ContosoPlugins.pdb", "stray local build");

        var staged = await Stage();

        File.ReadAllText(Path.Combine(staged, "PluginAssemblies/ContosoPlugins-1/ContosoPlugins.dll")).Should().Be("committed");
        File.Exists(Path.Combine(staged, "PluginAssemblies/ContosoPlugins-1/ContosoPlugins.pdb")).Should().BeFalse();
        File.Exists(Path.Combine(staged, "Other/Solution.xml")).Should().BeTrue();
    }

    [Fact]
    public async Task EnsureSlotsHaveBinaries_FailsNamingTheSlot_WhenBinaryIsGitignored()
    {
        Write("Solution/src/PluginAssemblies/ContosoPlugins-1/ContosoPlugins.dll.data.xml", AssemblyDataXml("Contoso.Plugins"));
        Write(".gitignore", "Solution/src/PluginAssemblies/**/*.dll\n");
        Commit();
        // Present on disk (a local pull put it there) but ignored, so not part of the commit.
        Write("Solution/src/PluginAssemblies/ContosoPlugins-1/ContosoPlugins.dll", "local only");

        var staged = await Stage();
        var act = () => SolutionPackService.EnsureSlotsHaveBinaries(staged);

        act.Should().Throw<FlowlineException>()
            .Where(e => e.ExitCode == ExitCode.ValidationFailed
                        && e.Message.Contains("Contoso.Plugins")
                        && e.Message.Contains("--binaries-from-build"));
    }

    [Fact]
    public async Task EnsureSlotsHaveBinaries_FailsTheSame_WhenBinaryIsAbsentEverywhere()
    {
        Write("Solution/src/WebResources/cr_Sales/main.js.data.xml", "<WebResource><Name>cr_Sales/main.js</Name></WebResource>");
        Commit();

        var staged = await Stage();
        var act = () => SolutionPackService.EnsureSlotsHaveBinaries(staged);

        act.Should().Throw<FlowlineException>().Where(e => e.Message.Contains("cr_Sales/main.js"));
    }

    [Fact]
    public async Task EnsureSlotsHaveBinaries_Passes_ForPluginPackageWithCommittedNupkg()
    {
        Write("Solution/src/pluginpackages/cr_Contoso.Plugins/pluginpackage.xml", """<pluginpackage uniquename="cr_Contoso.Plugins" />""");
        Write("Solution/src/pluginpackages/cr_Contoso.Plugins/package/cr_Contoso.Plugins.nupkg", "nupkg");
        Write("Solution/src/WebResources/cr_Sales/main.js", "js");
        Write("Solution/src/WebResources/cr_Sales/main.js.data.xml", "<WebResource><Name>cr_Sales/main.js</Name></WebResource>");
        Commit();

        var staged = await Stage();

        var act = () => SolutionPackService.EnsureSlotsHaveBinaries(staged);
        act.Should().NotThrow();
    }

    [Fact]
    public async Task ProduceZip_DirtyTree_FailsBeforeAnythingIsPacked_NamingTheCallingCommand()
    {
        Write("Test.slnx", """<Solution><Project Path="Solution/Contoso.cdsproj" Type="C#" /></Solution>""");
        Write("Solution/Contoso.cdsproj", "<Project />");
        Commit();
        Write("Solution/src/Other/Solution.xml", "<ImportExportXml><Changed /></ImportExportXml>");
        var layout = await SolutionFileLayout.LoadAsync(_root);
        var console = new TestConsole();

        var act = () => SolutionPackService.ProduceZipAsync(console, new SubprocessCapture(console), NullLogger.Instance, layout,
            new ProjectSolution { UniqueName = "Contoso" }, _root, output: null,
            binariesFromBuild: true, noBuild: false, forceDrift: false, forceDirty: false, "deploy", CancellationToken.None);

        var thrown = await act.Should().ThrowAsync<FlowlineException>();
        thrown.Which.ExitCode.Should().Be(ExitCode.DirtyWorkingDirectory);
        thrown.Which.Message.Should().EndWith("then deploy.");
        Directory.Exists(Path.Combine(_root, "artifacts")).Should().BeFalse();
    }

    // --force dirty packs what `git add -A` would commit: edits and new files, without deleted or ignored ones.
    [Fact]
    public async Task StageSolution_WithUncommitted_TakesEditsAndNewFiles_SkipsDeletedAndIgnored()
    {
        Write("Solution/src/Other/Customizations.xml", "<old />");
        Write("Solution/src/Entities/gone.xml", "<gone />");
        Write(".gitignore", "*.pdb\n");
        Commit();
        Write("Solution/src/Other/Customizations.xml", "<edited />");
        Write("Solution/src/Entities/new.xml", "<new />");
        Write("Solution/src/Entities/stray.pdb", "ignored");
        File.Delete(Path.Combine(_root, "Solution/src/Entities/gone.xml"));

        var staged = await SolutionPackService.StageTrackedSolutionAsync(SolutionFolder, _root, new SubprocessCapture(new TestConsole()), CancellationToken.None, includeUncommitted: true);
        _staged.Add(staged);

        File.ReadAllText(Path.Combine(staged, "Other/Customizations.xml")).Should().Be("<edited />");
        File.Exists(Path.Combine(staged, "Entities/new.xml")).Should().BeTrue();
        File.Exists(Path.Combine(staged, "Entities/gone.xml")).Should().BeFalse();
        File.Exists(Path.Combine(staged, "Entities/stray.pdb")).Should().BeFalse();
    }

    [Fact]
    public async Task ValidateGitClean_ForcedDirty_WarnsNamingTheFiles_AndReportsDirty()
    {
        Commit();
        Write("Solution/src/Other/Solution.xml", "<ImportExportXml><Changed /></ImportExportXml>");
        var console = new TestConsole();

        var dirty = await SolutionPackService.ValidateGitCleanAsync(console, [SolutionFolder], _root, new SubprocessCapture(console), "pack", forceDirty: true, CancellationToken.None);

        dirty.Should().BeTrue();
        console.Output.Should().Contain("Solution.xml").And.Contain("matches no commit");
    }

    [Fact]
    public async Task ValidateGitClean_CleanTree_ReportsClean_EvenWhenForced()
    {
        Commit();
        var console = new TestConsole();

        var dirty = await SolutionPackService.ValidateGitCleanAsync(console, [SolutionFolder], _root, new SubprocessCapture(console), "pack", forceDirty: true, CancellationToken.None);

        dirty.Should().BeFalse();
        console.Output.Should().BeEmpty();
    }

    async Task<string> Stage()
    {
        var staged = await SolutionPackService.StageTrackedSolutionAsync(SolutionFolder, _root, new SubprocessCapture(new TestConsole()), CancellationToken.None);
        _staged.Add(staged);
        return staged;
    }

    static string AssemblyDataXml(string simpleName) =>
        $"""<PluginAssembly FullName="{simpleName}, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null" />""";

    void Write(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    void Commit()
    {
        RunGit("add", "-A");
        RunGit("commit", "-m", "snapshot");
    }

    void RunGit(params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.WaitForExit();
    }
}
