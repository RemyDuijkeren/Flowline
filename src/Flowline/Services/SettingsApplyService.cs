using Flowline.Commands;
using Flowline.Core;
using Flowline.Core.Configure;
using Flowline.Core.Console;
using Flowline.Core.Deploy;
using Flowline.Core.Models;
using Microsoft.PowerPlatform.Dataverse.Client;
using Spectre.Console;

namespace Flowline.Services;

/// <summary>
/// Applies the settings file deploy was given, after the import. In a dry run it previews the same apply
/// against the target as it is before the import.
/// </summary>
/// <remarks>
/// A participant, not inline deploy code, so its outcome reaches deploy's exit-code resolution. It never
/// throws out of either hook: a throw would skip the participants after it and the resolver, and the import
/// has already landed by the time the post-import hook runs.
/// </remarks>
public class SettingsApplyService(
    IAnsiConsole console,
    Func<IOrganizationServiceAsync2, string, CancellationToken, Task<SolutionInventory>>? readInventory = null) : IPostDeployService
{
    public async Task RunPreImportAsync(PostDeployContext context, CancellationToken ct)
    {
        if (context.Settings is not { } settings || context.Mode != RunMode.DryRun) return;

        try
        {
            var inventory = await ReadInventoryAsync(context, ct);
            var (preview, notInTarget) = DeploySettingsFile.WithoutEntriesMissingFrom(settings, inventory);

            // Not a failure: the import adds these, so there is nothing to apply to yet.
            foreach (var name in notInTarget)
                console.Info($"{Markup.Escape(name)} isn't in the environment yet. The deploy adds it.");

            var outcome = await new ConfigureApplyService().ApplyAsync(
                context.Service, preview, inventory, RunMode.DryRun, ct, context.SettingsFileName);

            SettingsSupport.Report(console, outcome, RunMode.DryRun, EnvironmentName(context), Target(context), finishLine: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // A dry run's exit code stays deploy's own, so a preview that can't run says so and moves on.
            console.Warning($"Couldn't preview the settings apply. {Markup.Escape(ex.Message)}");
        }
    }

    public async Task<PostDeployOutcome> RunPostImportAsync(PostDeployContext context, CancellationToken ct)
    {
        if (context.Settings is not { } settings) return PostDeployOutcome.Clean;

        try
        {
            var inventory = await ReadInventoryAsync(context, ct);

            // Normal whatever the deploy's own mode is: --no-delete and managed deploys are report-only for
            // orphan cleanup, but the file's whole point is to be written.
            var outcome = await new ConfigureApplyService().ApplyAsync(
                context.Service, settings, inventory, RunMode.Normal, ct, context.SettingsFileName);

            SettingsSupport.Report(console, outcome, RunMode.Normal, EnvironmentName(context), Target(context), finishLine: false);

            return outcome.ExitCode switch
            {
                // The import landed, so a failed write is a finding, not a failed deploy.
                ExitCode.PartialSuccess => new PostDeployOutcome(outcome.Failed + (outcome.Ownership?.Failed ?? 0), false, ExitCode.PartialSuccess),
                // Interrupted: the file wasn't worked through, so it isn't a clean pass either.
                ExitCode.Inconclusive or ExitCode.Cancelled => new PostDeployOutcome(0, true, null),
                _ => PostDeployOutcome.Clean,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            console.Error($"The solution is imported, but its settings weren't applied. {Markup.Escape(ex.Message)} " +
                $"Fix that, then run 'flowline settings apply {Markup.Escape(context.Solution.EnvironmentUrl)} --settings-file {Markup.Escape(context.SettingsFileName ?? "<file>")}'.");
            return new PostDeployOutcome(1, false, ExitCode.PartialSuccess);
        }
    }

    static string Target(PostDeployContext context) => context.Role?.ToString().ToLowerInvariant() ?? context.Solution.EnvironmentUrl;

    static string EnvironmentName(PostDeployContext context) => context.EnvironmentDisplayName ?? context.Solution.EnvironmentUrl;

    Task<SolutionInventory> ReadInventoryAsync(PostDeployContext context, CancellationToken ct) =>
        readInventory is not null
            ? readInventory(context.Service, context.Solution.Name, ct)
            : console.Status().FlowlineSpinner().StartAsync(
                $"Reading [bold]{Markup.Escape(context.Solution.Name)}[/] components...",
                _ => SolutionComponentInventory.ReadAsync(context.Service, context.Solution.Name, ct));
}
