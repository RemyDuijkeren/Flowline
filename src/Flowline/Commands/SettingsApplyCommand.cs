using Flowline.Core.Dataverse;
using System.ComponentModel;
using Flowline.Core;
using Flowline.Core.Configure;
using Flowline.Core.Console;
using Flowline.Core.Models;
using Flowline.Diagnostics;
using Flowline.Services;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Flowline.Commands;

/// <summary>Applies a per-environment settings file to a Dataverse environment.</summary>
public class SettingsApplyCommand(
    CommandServices services,
    DataverseConnector dataverseConnector)
    : SettingsCommandBase<SettingsApplyCommand.Settings>(services, dataverseConnector)
{
    public sealed class Settings : SettingsSettings
    {
        [CommandArgument(0, "<target>")]
        [Description("Target environment: prod, uat, test, dev, or a URL")]
        public string Target { get; set; } = null!;

        [CommandOption("--settings-file <path>")]
        [Description("Apply this settings file instead of the one beside the .cdsproj")]
        public string? SettingsFile { get; set; }
    }

    protected override bool IsStandalone(Settings settings) =>
        SettingsSupport.ResolveStandalone(settings.SolutionName, null, Directory.GetCurrentDirectory());

    protected override async Task<int> ExecuteFlowlineAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var (standalone, _) = ResolveProjectMode(settings);
        var role = ResolveRoleOrThrow(settings.Target, standalone);

        var (env, profile) = await Environments.ResolveAsync(Config, settings.Target, role, cancellationToken);

        var location = await ResolveSettingsFileAsync(
            settings.SettingsFile, role, standalone, null, forWriting: false, cancellationToken);

        if (!location.Exists)
            throw new FlowlineException(ExitCode.NotFound,
                $"No settings file at '{ConsolePath.FormatRelativePath(location.Path, RootFolder)}'. " +
                $"Run 'flowline settings capture {settings.Target}' to create one.");

        // Before connecting: a run missing a value stops without having touched the environment, and
        // without making anyone wait for a connection first.
        var document = SettingsValueReferences.Resolve(
            SettingsFileReader.Read(location.Path), Environment.GetEnvironmentVariable,
            IsInteractive() ? AskForValue : null);

        var fileName = ConsolePath.FormatRelativePath(location.Path, RootFolder, markup: false);
        ConfigureApplyService.ValidateDeclaredValues(document, fileName);

        var solutionName = await ResolveSolutionNameAsync(settings, standalone, null, env, cancellationToken);

        var mode = settings.DryRun ? RunMode.DryRun : RunMode.Normal;
        var (service, _) = await ConnectToDataverseAsync(DataverseConnector, env.EnvironmentUrl!, cancellationToken, profile);

        var inventory = await ReadInventoryAsync(service, solutionName, cancellationToken);

        Console.Info(SettingsSupport.BuildResolutionNote(location));

        var outcome = await new ConfigureApplyService()
            .ApplyAsync(service, document, inventory, mode, cancellationToken, fileName);

        SettingsSupport.Report(Console, outcome, mode, env.DisplayName ?? settings.Target);

        return (int)outcome.ExitCode;
    }

    string AskForValue(string name, IReadOnlyList<string> usedBy) =>
        Console.Prompt(new TextPrompt<string>(FlowlineConsoleExtensions.Question(
            $"Value for {Markup.Escape(name)} ({Markup.Escape(string.Join(", ", usedBy))}):")).Secret());
}
