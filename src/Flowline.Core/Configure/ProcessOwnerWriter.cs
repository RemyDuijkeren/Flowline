using System.ServiceModel;
using Flowline.Core.Models;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;

namespace Flowline.Core.Configure;

/// <summary>Why a declared owner could not be used at all.</summary>
public enum OwnerProblem
{
    /// <summary>The owner exists and is enabled.</summary>
    None,

    /// <summary>The target has no user with that UPN or application ID.</summary>
    NotFound,

    /// <summary>The user exists and is disabled, so flows owned by it would stop.</summary>
    Disabled,
}

/// <summary>One process given a new owner, or the attempt to.</summary>
/// <param name="FromOwner">Who owned it before, by name.</param>
/// <param name="Detail">Why, for a failure; <c>"would change"</c> for a dry run.</param>
/// <param name="ToOwner">Who it was given to, by name. Carried here so an interrupted run can still say.</param>
public sealed record Reassignment(
    ConfigurableComponentKind Kind,
    string Name,
    string FromOwner,
    ComponentOutcomeKind Outcome,
    string? Detail = null,
    string? ToOwner = null);

/// <summary>What the owner tier of one apply did.</summary>
/// <param name="Declared">The owner the file declares, or <c>null</c> when it declares none.</param>
/// <param name="Owner">The declared owner as found in the target; <c>null</c> when not found or not declared.</param>
/// <param name="Problem">Why the declared owner could not be used, if it could not.</param>
/// <param name="Reassignments">One entry per process whose owner differed.</param>
/// <param name="HintOwners">
/// The owners to name in the mixed-or-disabled hint, read after reassignment: empty when one enabled owner
/// now holds every cloud flow and classic workflow.
/// </param>
public sealed record OwnershipOutcome(
    ProcessOwner? Declared,
    OwnerPrincipal? Owner,
    OwnerProblem Problem,
    IReadOnlyList<Reassignment> Reassignments,
    IReadOnlyList<OwnerPrincipal> HintOwners)
{
    /// <summary>Failures that count toward a partial-success exit; an unusable owner counts once.</summary>
    public int Failed =>
        Reassignments.Count(r => r.Outcome == ComponentOutcomeKind.Failed) + (Problem == OwnerProblem.None ? 0 : 1);

    /// <summary>Processes that were, or in a dry run would be, given the new owner.</summary>
    public int Reassigned => Reassignments.Count(r => r.Outcome == ComponentOutcomeKind.Applied);
}

/// <summary>The owner tier's result, and the inventory the state tier should see after it.</summary>
public sealed record ProcessOwnerWriteResult(OwnershipOutcome? Outcome, SolutionInventory Inventory);

/// <summary>Gives every cloud flow and classic workflow the owner the settings file declares.</summary>
/// <remarks>
/// <b>A cloud flow keeps its state.</b> Its owner is one column write, which Microsoft's own sample makes
/// on a flow without turning it off. Turning it off and on would add a window where its trigger fires into
/// nothing, and a second way to fail, for no gain.
///
/// <b>A classic workflow that is on is turned off first,</b> because Dataverse refuses to assign a published
/// workflow to anyone but the caller (<c>PublishedWorkflowOwnershipChange</c>, 0x8004500C). It is turned
/// back on afterwards only when the file doesn't name it: one the file names is left off, and the state
/// tier that runs next applies the declared state under the new owner. When the owner write fails after
/// the workflow was turned off, it is turned back on all the same, so a missing privilege never leaves a
/// solution's workflows switched off.
/// </remarks>
public static class ProcessOwnerWriter
{
    const int PrivilegeDenied = unchecked((int)0x80040220);
    const int PrincipalPrivilegeDenied = unchecked((int)0x80040231);
    const int UserNotAssignedRoles = unchecked((int)0x80042F09);
    const int FlowServiceClientError = unchecked((int)0x80060467);
    const int WorkflowPublishedByNonOwner = unchecked((int)0x8004500B);

    /// <param name="reassignments">
    /// Filled as the run goes, so an interrupted run can still report the processes it already changed.
    /// </param>
    public static async Task<ProcessOwnerWriteResult> ApplyAsync(
        IOrganizationServiceAsync2 service,
        SettingsDocument document,
        SolutionInventory inventory,
        RunMode mode,
        List<Reassignment> reassignments,
        CancellationToken ct)
    {
        var processes = inventory.OfKinds(ProcessOwnership.Kinds).ToList();
        if (processes.Count == 0)
            return new ProcessOwnerWriteResult(null, inventory);

        var declared = document.ProcessOwner;
        if (declared is null)
            return new ProcessOwnerWriteResult(
                new OwnershipOutcome(null, null, OwnerProblem.None, [],
                    await ProcessOwnership.ReadHintOwnersAsync(service, inventory, ct).ConfigureAwait(false)),
                inventory);

        var resolved = await ProcessOwnership.ResolveAsync(service, declared, ct).ConfigureAwait(false);
        var problem = resolved is null ? OwnerProblem.NotFound
            : resolved.IsDisabled ? OwnerProblem.Disabled
            : OwnerProblem.None;

        if (resolved is null || problem != OwnerProblem.None)
            return new ProcessOwnerWriteResult(
                new OwnershipOutcome(declared, resolved, problem, [],
                    await ProcessOwnership.ReadHintOwnersAsync(service, inventory, ct).ConfigureAwait(false)),
                inventory);

        // The steady state of a re-run: one enabled owner holds everything, so there is nothing to write or name.
        if (processes.All(p => p.Owner?.Id == resolved.Id))
            return new ProcessOwnerWriteResult(new OwnershipOutcome(declared, resolved, OwnerProblem.None, [], []), inventory);

        var owners = await ProcessOwnership.ReadOwnersAsync(service, inventory, ct).ConfigureAwait(false);
        OwnerPrincipal CurrentOwner(InventoryComponent c) => ProcessOwnership.OwnerOf(c, owners);

        var leftOff = new HashSet<Guid>();
        var keptOldOwner = new HashSet<Guid>();

        foreach (var process in processes.Where(p => p.Owner?.Id != resolved.Id))
        {
            ct.ThrowIfCancellationRequested();
            var from = CurrentOwner(process).Name;

            if (mode.IsReportOnly())
            {
                reassignments.Add(new Reassignment(process.Kind, process.Name, from, ComponentOutcomeKind.Applied, "would change", resolved.Name));
                continue;
            }

            // Left off for the state tier only when that tier will find this exact workflow. A declared name
            // two workflows share is skipped there as ambiguous, and both would stay off.
            var named = document.StateSection(process.Kind)?
                .Any(e => inventory.Match(process.Kind, e.Name).Component?.Id == process.Id) ?? false;
            var turnOff = process.Kind == ConfigurableComponentKind.Workflow && process.Enabled == true;

            var (outcome, ownerChanged, isOff) = await ReassignAsync(
                    service, process, resolved, from, turnOff, turnBackOn: turnOff && !named, reassignments, ct)
                .ConfigureAwait(false);
            reassignments.Add(outcome);

            if (!ownerChanged) keptOldOwner.Add(process.Id);
            if (isOff) leftOff.Add(process.Id);
        }

        var after = processes.Select(p => keptOldOwner.Contains(p.Id) ? CurrentOwner(p) : resolved);

        return new ProcessOwnerWriteResult(
            new OwnershipOutcome(declared, resolved, OwnerProblem.None, reassignments, ProcessOwnership.HintOwners(after)),
            leftOff.Count == 0
                ? inventory
                : new SolutionInventory([.. inventory.Components.Select(c => leftOff.Contains(c.Id) ? c with { Enabled = false, Suspended = false } : c)]));
    }

    /// <returns>The reassignment, whether the owner changed, and whether the workflow ended off.</returns>
    /// <param name="reassignments">Where an interrupted reassignment is recorded before the interruption rethrows.</param>
    static async Task<(Reassignment Outcome, bool OwnerChanged, bool LeftOff)> ReassignAsync(
        IOrganizationServiceAsync2 service, InventoryComponent process, OwnerPrincipal owner, string from,
        bool turnOff, bool turnBackOn, List<Reassignment> reassignments, CancellationToken ct)
    {
        Reassignment Failed(string detail) => new(process.Kind, process.Name, from, ComponentOutcomeKind.Failed, detail, owner.Name);

        if (turnOff && await TryAsync(service, ComponentStateWriter.BuildStateUpdate(process, false)!, ct).ConfigureAwait(false) is { } offFault)
            return (Failed($"Couldn't turn '{process.Name}' off to reassign it (error 0x{offFault.ErrorCode:X8}). It's unchanged."), false, false);

        try
        {
            return await ReassignTurnedOffAsync(service, process, owner, from, turnOff, turnBackOn, Failed, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (turnOff && ex is not FaultException<OrganizationServiceFault>)
        {
            // Cancelled or cut off between the off write and the end: the state tier won't run after this, so
            // the workflow goes back on here whatever the file declares. Bounded, and on its own token, because
            // the run's token may be the reason we are here.
            using var restore = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            bool restored;
            try { restored = await TryAsync(service, ComponentStateWriter.BuildStateUpdate(process, true)!, restore.Token).ConfigureAwait(false) is null; }
            catch (Exception) { restored = false; }

            reassignments.Add(Failed(restored
                ? $"Interrupted while reassigning '{process.Name}'. It was turned back on; re-run to reassign it."
                : $"Interrupted while reassigning '{process.Name}', and Flowline couldn't turn it back on. It's off until you turn it on."));
            throw;
        }
    }

    static async Task<(Reassignment Outcome, bool OwnerChanged, bool LeftOff)> ReassignTurnedOffAsync(
        IOrganizationServiceAsync2 service, InventoryComponent process, OwnerPrincipal owner, string from,
        bool turnOff, bool turnBackOn, Func<string, Reassignment> Failed, CancellationToken ct)
    {
        var ownerUpdate = new Entity("workflow", process.Id)
        {
            ["ownerid"] = new EntityReference(owner.IsTeam ? "team" : "systemuser", owner.Id),
        };

        if (await TryAsync(service, ownerUpdate, ct).ConfigureAwait(false) is { } ownerFault)
        {
            // Back on under its old owner, whatever the file says: the state tier still applies a declared
            // state afterwards, and an undeclared workflow should end where it started.
            var backOn = !turnOff
                || await TryAsync(service, ComponentStateWriter.BuildStateUpdate(process, true)!, ct).ConfigureAwait(false) is null;

            var stillOff = backOn ? "" : " It's also off: Flowline couldn't turn it back on, so turn it on in the maker portal.";

            return (Failed(ownerFault.ErrorCode switch
            {
                PrivilegeDenied =>
                    $"Couldn't reassign '{process.Name}': Flowline's identity needs the Change Owner privilege on processes " +
                    "(prvChangeOwnerIdOfWorkflow). System Administrator has it.",
                PrincipalPrivilegeDenied or UserNotAssignedRoles =>
                    $"Couldn't reassign '{process.Name}': {owner.Name} has no security role that lets it own processes. Give it one, then re-run.",
                // Seen live: the Flow service checks the new owner's license against the flow's connectors.
                FlowServiceClientError when ownerFault.Message?.Contains("MissingAdequateQuotaPolicy") == true =>
                    $"Couldn't reassign '{process.Name}': Power Automate says {owner.Name} needs a license that covers this flow's " +
                    "premium connectors, such as Power Automate Premium. Assign one, then re-run.",
                FlowServiceClientError =>
                    $"Power Automate refused to reassign '{process.Name}': {ownerFault.Message}",
                _ => $"Dataverse refused to reassign '{process.Name}' (error 0x{ownerFault.ErrorCode:X8}).",
            } + stillOff), false, !backOn);
        }

        if (turnBackOn && await TryAsync(service, ComponentStateWriter.BuildStateUpdate(process, true)!, ct).ConfigureAwait(false) is { } onFault)
            return (Failed(onFault.ErrorCode is PrivilegeDenied or WorkflowPublishedByNonOwner
                ? $"Reassigned, but couldn't turn '{process.Name}' back on: turning on a workflow someone else owns needs " +
                  "the 'Act on Behalf of Another User' privilege. It's off until you turn it on or re-run with that privilege."
                : $"Reassigned, but couldn't turn '{process.Name}' back on (error 0x{onFault.ErrorCode:X8}). It's off until you turn it on."),
                true, true);

        return (new Reassignment(process.Kind, process.Name, from, ComponentOutcomeKind.Applied, ToOwner: owner.Name), true, turnOff && !turnBackOn);
    }

    /// <summary>Writes one update, returning the fault instead of throwing.</summary>
    static async Task<OrganizationServiceFault?> TryAsync(IOrganizationServiceAsync2 service, Entity update, CancellationToken ct)
    {
        try
        {
            await service.UpdateAsync(update, ct).ConfigureAwait(false);
            return null;
        }
        catch (FaultException<OrganizationServiceFault> ex)
        {
            return ex.Detail ?? new OrganizationServiceFault();
        }
    }
}
