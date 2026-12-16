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

        Report(outcome, mode, env.DisplayName ?? settings.Target);

        return (int)outcome.ExitCode;
    }

    string AskForValue(string name, IReadOnlyList<string> usedBy) =>
        Console.Prompt(new TextPrompt<string>(FlowlineConsoleExtensions.Question(
            $"Value for {Markup.Escape(name)} ({Markup.Escape(string.Join(", ", usedBy))}):")).Secret());

    /// <summary>
    /// Reports every component on its own line, then the one summary line.
    /// </summary>
    /// <remarks>
    /// Values never appear; names and states always do. A run whose only signal is an exit code leaves an
    /// operator, or an agent, nothing to act on.
    /// </remarks>
    void Report(ApplyOutcome outcome, RunMode mode, string environment)
    {
        foreach (var component in outcome.Components)
        {
            var name = Markup.Escape(component.Name);
            switch (component.Outcome)
            {
                case ComponentOutcomeKind.Applied when mode.IsReportOnly() && component.Detail == ComponentValueWriter.WouldClearDetail:
                    Console.Info(SettingsSupport.BuildWouldClearLine(component.Name));
                    break;
                case ComponentOutcomeKind.Applied when mode.IsReportOnly():
                    Console.Info(SettingsSupport.BuildWouldChangeLine(component.Name));
                    break;
                case ComponentOutcomeKind.Applied when component.Detail == ComponentValueWriter.ClearedDetail:
                    Console.Ok(SettingsSupport.BuildClearedLine(component.Name));
                    break;
                case ComponentOutcomeKind.Applied:
                    Console.Ok(SettingsSupport.BuildUpdatedLine(component.Name, component.WasSuspended));
                    break;
                case ComponentOutcomeKind.Unchanged:
                    Console.Verbose($"{name} already matches");
                    break;
                case ComponentOutcomeKind.Skipped:
                    Console.Skip(Markup.Escape(component.Detail ?? $"{component.Name} skipped"));
                    break;
                case ComponentOutcomeKind.Failed:
                    Console.Error(Markup.Escape(
                        component.Detail ?? SettingsSupport.BuildFailedLine(component.Name)));
                    break;
            }
        }

        foreach (var empty in outcome.EmptyConnectionIds ?? [])
            Console.Warning(Markup.Escape(SettingsSupport.BuildEmptyConnectionIdWarning(empty.Name, empty.HasBinding)));

        if (outcome.Ownership is { } ownership)
            ReportOwnership(ownership, mode);

        foreach (var undeclared in outcome.Undeclared)
            Console.Verbose($"Not recorded in the settings file: {Markup.Escape(undeclared)}");

        if (outcome.Undeclared.Count > 0)
            Console.Warning(SettingsSupport.BuildUndeclaredWarning(outcome.Undeclared.Count));

        // Once for the run, not once per form: a release that switches six forms on one table needs one
        // publish, and six identical lines would read as six problems.
        if (outcome.TablesNeedingPublish.Count > 0)
        {
            var failures = outcome.PublishFailures ?? [];

            if (failures.Count > 0)
                Console.Warning(Markup.Escape(SettingsSupport.BuildPublishFailedLine(
                    [.. failures.Select(f => f.Table)], failures[0].Detail)));

            var published = outcome.TablesNeedingPublish
                .Where(t => !failures.Any(f => string.Equals(f.Table, t, StringComparison.OrdinalIgnoreCase)))
                .ToArray();

            if (published.Length > 0)
            {
                Console.Ok(Markup.Escape(SettingsSupport.BuildPublishedLine(published)));
                Console.Verbose(Markup.Escape(SettingsSupport.BuildPublishScopeNote(published)));
            }
        }
        else if (outcome.ReportOnly && outcome.Components.Any(c =>
                     c is { Kind: ConfigurableComponentKind.Form, Outcome: ComponentOutcomeKind.Applied }))
        {
            Console.Info(Markup.Escape(SettingsSupport.BuildWouldPublishLine(
                [.. outcome.Components
                    .Where(c => c is { Kind: ConfigurableComponentKind.Form, Outcome: ComponentOutcomeKind.Applied })
                    .Select(c => c.Table).OfType<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.OrdinalIgnoreCase)])));
        }

        Console.Info(outcome.SummaryLine());

        // An interrupted run must not sign off as if it finished the file. The components above are what it
        // reached, and re-running is safe, so that is the whole message.
        if (outcome.Cancelled)
        {
            Console.Warning(SettingsSupport.BuildCancelledMessage(environment));
            return;
        }

        // One finish line, always last. A real apply used to end on the summary and never reach one.
        Console.Done(mode.IsReportOnly()
            ? SettingsSupport.BuildDryRunCompleteMessage(environment)
            : SettingsSupport.BuildAppliedMessage(environment));
    }

    void ReportOwnership(OwnershipOutcome ownership, RunMode mode)
    {
        if (ownership.Problem == OwnerProblem.NotFound)
            Console.Error(SettingsSupport.BuildOwnerNotFoundLine(ownership.Declared!));
        else if (ownership.Problem == OwnerProblem.Disabled)
            Console.Error(SettingsSupport.BuildOwnerDisabledLine(ownership.Owner!.Name));

        foreach (var reassignment in ownership.Reassignments)
        {
            if (reassignment.Outcome == ComponentOutcomeKind.Failed)
            {
                Console.Error(Markup.Escape(reassignment.Detail ?? SettingsSupport.BuildFailedLine(reassignment.Name)));
                continue;
            }

            var line = SettingsSupport.BuildReassignedLine(reassignment.Name, reassignment.FromOwner,
                reassignment.ToOwner ?? ownership.Owner?.Name ?? "", mode.IsReportOnly());
            if (mode.IsReportOnly()) Console.Info(line);
            else Console.Ok(line);
        }

        if (ownership is { Problem: OwnerProblem.None, Owner.IsApplicationUser: true })
            Console.Info(SettingsSupport.BuildApplicationOwnerLicensingLine(ownership.Owner.Name));

        if (ownership.HintOwners.Count > 0)
            Console.Warning(SettingsSupport.BuildOwnerHint(ownership.HintOwners, ownerDeclared: ownership.Declared is not null));
    }
}
