using System.ComponentModel;
using Flowline.Core;
using Flowline.Core.Config;
using Flowline.Core.Console;
using Flowline.Core.Solutions;
using Flowline.Services;
using Flowline.Settings;
using Flowline.Utils;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Flowline.Commands;

/// <summary>
/// <c>flowline pack</c> — packs the committed solution into the same versioned zip <c>deploy</c> would import,
/// without a target environment, so CI can build the artifact once and hand it to a customer or to
/// <c>deploy --path</c>.
/// </summary>
public class PackCommand(CommandServices services) : FlowlineCommand<PackCommand.Settings>(services)
{
    public sealed class Settings : DataverseSettings
    {
        [CommandOption("-o|--output <dir>")]
        [Description("Folder to write the zip to (default: artifacts/ next to the solution)")]
        public string? Output { get; set; }

        [CommandOption("--skip-solution-check")]
        [Description("Skip the solution checker gate")]
        [DefaultValue(false)]
        public bool SkipSolutionCheck { get; set; } = false;

        [CommandOption("--binaries-from-build")]
        [Description("Pack plugin and web resource binaries from a fresh build instead of the committed copies; the rest of the solution stays as committed")]
        [DefaultValue(false)]
        public bool BinariesFromBuild { get; set; } = false;

        [CommandOption("--unmanaged")]
        [Description("This run only: pack the unmanaged zip from a managed project. Not saved to .flowline")]
        [DefaultValue(false)]
        public bool Unmanaged { get; set; } = false;

        [CommandOption("--no-build")]
        [Description("With --binaries-from-build: skip 'dotnet build' and use the existing Release output")]
        [DefaultValue(false)]
        public bool NoBuild { get; set; } = false;
    }

    // "drift": a committed binary that differs from the local build output.
    // "dirty": uncommitted changes in the pack inputs, packed as they are on disk.
    internal static readonly string[] ValidSpecifiers = ["drift", "dirty", "all"];
    protected override string[] ValidForceSpecifiers => ValidSpecifiers;

    protected override async Task<int> ExecuteFlowlineAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var sln = PackSolution(Config.Solution ?? throw new FlowlineException(ExitCode.ConfigInvalid, "No solution configured — run 'clone' first."),
            settings.Unmanaged);
        var layout = await SolutionFileLayout.LoadAsync(RootFolder, cancellationToken);

        SolutionPackService.ValidateBuildFlags(usingExplicitArtifact: false, settings.BinariesFromBuild, settings.NoBuild);

        var (zipPath, version, _) = await SolutionPackService.ProduceZipAsync(Console, _capture, Logger, layout, sln, RootFolder, settings.Output,
            settings.BinariesFromBuild, settings.NoBuild, RuntimeOptions.HasForce("drift"), RuntimeOptions.HasForce("dirty"), "pack", cancellationToken);
        Console.Ok($"Packed [bold]{sln.UniqueName}[/] {version} ({(sln.IncludeManaged ? "managed" : "unmanaged")})");

        if (settings.SkipSolutionCheck)
            Console.Skip("Solution checker — skipping (--skip-solution-check)");
        else
            await RunSolutionCheckAsync(zipPath, cancellationToken);

        SolutionPackService.PublishArtifactForCi(Logger, zipPath, sln.UniqueName, version);

        Console.Done($"Packed to {ConsolePath.FormatRelativePath(zipPath, RootFolder)}. Hand it over, or import it with 'deploy <env> --path'.");
        return 0;
    }

    // A managed project's source holds both types, so it can pack either; an unmanaged-only one already packs
    // unmanaged. A copy, so the saved setting stays as it is.
    internal static ProjectSolution PackSolution(ProjectSolution configured, bool unmanaged) =>
        unmanaged && configured.IncludeManaged
            ? new ProjectSolution { UniqueName = configured.UniqueName, IncludeManaged = false, PluginPackageMode = configured.PluginPackageMode, Generate = configured.Generate }
            : configured;

    async Task RunSolutionCheckAsync(string zipPath, CancellationToken ct)
    {
        try
        {
            // No environment: pac checks with the active auth profile, so pack needs a PAC login but no target.
            await SolutionCheckService.RunAsync(Console, _capture, zipPath, environmentUrl: null, ct);
        }
        catch (FlowlineException ex) when (ex.ExitCode == ExitCode.ConnectionFailed)
        {
            throw new FlowlineException(ExitCode.ConnectionFailed, BuildCheckerUnavailableMessage(ex.Message), ex);
        }
    }

    internal static string BuildCheckerUnavailableMessage(string checkerMessage) =>
        $"{checkerMessage.TrimEnd('.')}, or pass --skip-solution-check to pack without it.";
}
