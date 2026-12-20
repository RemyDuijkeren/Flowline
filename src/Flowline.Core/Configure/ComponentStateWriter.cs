using System.Diagnostics;
using System.ServiceModel;
using Flowline.Core.Models;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;

namespace Flowline.Core.Configure;

/// <summary>What happened to one component during an apply.</summary>
public enum ComponentOutcomeKind
{
    /// <summary>Already in the declared state. Nothing was written.</summary>
    Unchanged,

    /// <summary>The declared state was written.</summary>
    Applied,

    /// <summary>Named by the file but absent from the target — an R8 skip, exit-code neutral.</summary>
    Skipped,

    /// <summary>The write was attempted and Dataverse refused it.</summary>
    Failed,
}

/// <summary>The result of applying one declared component.</summary>
/// <param name="Kind">Which class the component belongs to.</param>
/// <param name="Name">The declared name, so a report can name it without re-deriving anything.</param>
/// <param name="Outcome">What happened.</param>
/// <param name="Detail">Why, for a skip or a failure. Never carries a component value (R10a).</param>
/// <param name="WasSuspended">
/// Set when a cloud flow or classic workflow was in the Suspended state before being activated, so KTD8's report can say so and a
/// re-suspension by the platform stays visible.
/// </param>
/// <param name="Table">
/// The table a form or a view belongs to, carried so a run can name which tables still need a publish.
/// <c>null</c> for every class that needs none.
/// </param>
public sealed record ComponentOutcome(
    ConfigurableComponentKind Kind,
    string Name,
    ComponentOutcomeKind Outcome,
    string? Detail = null,
    bool WasSuspended = false,
    string? Table = null);

/// <summary>Turns any class with an on and an off on or off (R7, KTD7, KTD8).</summary>
/// <remarks>
/// State is written by updating <c>statecode</c> and <c>statuscode</c> directly, following
/// <c>OrphanCleanupService.TryDeactivateWorkflowAsync</c>. Nothing in this codebase uses
/// <c>SetStateRequest</c>, which is the deprecated route.
///
/// <b>The tables do not agree on polarity.</b> A workflow is on at statecode 1; a plugin step and a view
/// are on at statecode 0. Every pair below is confirmed against a shipping implementation or Flowline's
/// own deactivation path, because getting one backwards silently inverts every declaration in a settings
/// file. A form is the exception to the shape as well as the polarity: it carries its own
/// <c>formactivationstate</c> column and no statuscode at all.
/// </remarks>
public static class ComponentStateWriter
{
    // workflow: State { Draft = 0, Activated = 1, Suspended = 2 }, Status { Draft = 1, Activated = 2 }
    const int WorkflowStateDraft = 0;
    const int WorkflowStateActivated = 1;
    internal const int WorkflowStateSuspended = 2;
    const int WorkflowStatusDraft = 1;
    const int WorkflowStatusActivated = 2;

    // sdkmessageprocessingstep: statecode 0 Enabled / 1 Disabled, statuscode 1 Enabled / 2 Disabled
    const int StepStateEnabled = 0;
    const int StepStateDisabled = 1;
    const int StepStatusEnabled = 1;
    const int StepStatusDisabled = 2;

    // savedquery: statecode 0 Active / 1 Inactive, statuscode 1 Active / 2 Inactive
    const int ViewStateActive = 0;
    const int ViewStateInactive = 1;
    const int ViewStatusActive = 1;
    const int ViewStatusInactive = 2;

    /// <summary>Applies one declared state, or reports why it could not be applied.</summary>
    /// <param name="currentlySuspended">
    /// Whether the component was Suspended before this call, which only a caller reading the raw statecode
    /// can know — <see cref="InventoryComponent.Enabled"/> flattens Suspended to not-active. Required, not
    /// defaulted: a suspended flow reads as not-enabled, so a caller that silently omitted this would have a
    /// declared-off flow report Unchanged and stay Suspended (KTD7, KTD8). A plugin step has no third state,
    /// so its caller always passes <c>false</c>.
    /// </param>
    public static async Task<ComponentOutcome> ApplyAsync(
        IOrganizationServiceAsync2 service,
        InventoryComponent component,
        bool desiredEnabled,
        RunMode mode,
        CancellationToken ct,
        bool currentlySuspended)
    {
        if (component.Enabled == desiredEnabled && !currentlySuspended)
            return new ComponentOutcome(component.Kind, component.Name, ComponentOutcomeKind.Unchanged,
                Table: component.Table);

        // Pre-empted rather than left to the fault, because this one is both certain and actionable.
        // Dataverse answers "Default views cannot be deactivated", which arrives here as an error code
        // that tells an operator nothing about what to do instead (confirmed live).
        if (component is { Kind: ConfigurableComponentKind.View, IsDefault: true } && !desiredEnabled)
            return new ComponentOutcome(component.Kind, component.Name, ComponentOutcomeKind.Failed,
                $"'{component.Name}' is the table's default view, and Dataverse won't deactivate one. " +
                "Make another view the default first, then re-run.");

        var update = BuildStateUpdate(component, desiredEnabled);
        if (update is null)
            return new ComponentOutcome(component.Kind, component.Name, ComponentOutcomeKind.Skipped,
                $"{component.Kind} carries a value rather than an on/off state.");

        // Report-only stops here rather than before the comparison above, so a dry run reports exactly the
        // components a real run would change. Deciding it earlier reported every declared component as a
        // change, which made the preview useless for the one thing it is for.
        if (mode.IsReportOnly())
            return new ComponentOutcome(component.Kind, component.Name, ComponentOutcomeKind.Applied,
                "would change", WasSuspended: currentlySuspended, Table: component.Table);

        try
        {
            await service.UpdateAsync(update, ct).ConfigureAwait(false);
            return new ComponentOutcome(component.Kind, component.Name, ComponentOutcomeKind.Applied,
                WasSuspended: currentlySuspended, Table: component.Table);
        }
        catch (FaultException<OrganizationServiceFault> ex)
        {
            return new ComponentOutcome(component.Kind, component.Name, ComponentOutcomeKind.Failed,
                DescribeFault(component, ex));
        }
    }

    /// <summary>Builds the state update for a component, or <c>null</c> for a class with no state.</summary>
    internal static Entity? BuildStateUpdate(InventoryComponent component, bool enabled) => component.Kind switch
    {
        // Every process class writes the same table. A cloud flow, a classic workflow, a business rule, a
        // business process flow and an action are all `workflow` rows separated only by category, which the
        // inventory has already read, and they share one statecode: 0 Draft, 1 Activated, 2 Suspended.
        //
        // The three added last are the reason this is a list rather than a pair. Leaving them out of it did
        // not fail loudly: the default arm returns null, which the caller reports as skipped, so
        // `settings toggle --type rule <name> --off` said it had refused the write rather than that it could
        // not make one.
        ConfigurableComponentKind.CloudFlow
            or ConfigurableComponentKind.Workflow
            or ConfigurableComponentKind.BusinessRule
            or ConfigurableComponentKind.BusinessProcessFlow
            or ConfigurableComponentKind.Action => new Entity("workflow", component.Id)
        {
            ["statecode"] = new OptionSetValue(enabled ? WorkflowStateActivated : WorkflowStateDraft),
            ["statuscode"] = new OptionSetValue(enabled ? WorkflowStatusActivated : WorkflowStatusDraft),
        },
        ConfigurableComponentKind.PluginStep => new Entity("sdkmessageprocessingstep", component.Id)
        {
            ["statecode"] = new OptionSetValue(enabled ? StepStateEnabled : StepStateDisabled),
            ["statuscode"] = new OptionSetValue(enabled ? StepStatusEnabled : StepStatusDisabled),
        },
        // A form is the one class here with no statecode. Activation is its own column, so there is no
        // statuscode to keep in step -- writing one would be rejected.
        ConfigurableComponentKind.Form => new Entity("systemform", component.Id)
        {
            ["formactivationstate"] = new OptionSetValue(enabled
                ? SolutionComponentInventory.FormActivationStateActive
                : SolutionComponentInventory.FormActivationStateInactive),
        },
        ConfigurableComponentKind.View => new Entity("savedquery", component.Id)
        {
            ["statecode"] = new OptionSetValue(enabled ? ViewStateActive : ViewStateInactive),
            ["statuscode"] = new OptionSetValue(enabled ? ViewStatusActive : ViewStatusInactive),
        },
        _ => null,
    };

    /// <summary>
    /// Turns a Dataverse fault into a message that names the component and, where known, the fix.
    /// </summary>
    /// <remarks>
    /// The fault's own text is not echoed: a Dataverse fault on a value write commonly quotes the rejected
    /// value, and R10a keeps values off every output surface. The classification matches
    /// <c>OrphanCleanupService</c>'s so the two commands describe the same fault the same way.
    /// </remarks>
    internal static string DescribeFault(InventoryComponent component, FaultException<OrganizationServiceFault> ex)
    {
        // Turning a cloud flow on goes through the flow service, whose error code is carried in the fault
        // text in any language. Matched before the dependency check, and only the code is read, never echoed.
        if (HasFlowErrorCode(ex, "ChildFlowNeverPublished"))
            return $"'{component.Name}' calls a child flow that has never been on in this environment. " +
                   "Turn the child flow on, or declare it on in the settings file, then re-run.";

        // Known gap, deliberately not fixed yet (decided 2026-12-20). The flow service checks that the account
        // turning a flow on owns or may use every connection the flow uses. A pipeline's service principal
        // usually doesn't, while the settings file's ProcessOwner usually does, so the candidate fix is: on
        // this code, when ProcessOwner is set, retry the state update impersonating the owner (CallerId), the
        // way classic workflows are already reassigned, and report that it was turned on as the owner. This
        // is ALM Accelerator's "activate as" setting.
        // Unverified: whether the flow service honours impersonation for the connection check at all. Test
        // first on automatevalue-dev with an application user the connections aren't shared with, then build
        // it only if the impersonated update turns the flow on. The event below marks runs that hit it.
        if (HasFlowErrorCode(ex, "ConnectionAuthorizationFailed"))
        {
            Activity.Current?.AddEvent(new ActivityEvent("flow.activation.connection_unauthorized",
                tags: new ActivityTagsCollection { ["component.kind"] = component.Kind.ToString() }));
            return $"'{component.Name}' uses a connection the signed-in account can't use. " +
                   "Share the flow's connections with that account, or sign in as their owner, then re-run.";
        }

        if (IsDependencyFault(ex))
            return $"'{component.Name}' is blocked by a dependency — another component still references it. " +
                   "Remove or update that reference, then re-run.";

        var code = ex.Detail?.ErrorCode ?? 0;
        return $"Dataverse refused the change to '{component.Name}' (error 0x{code:X8}).";
    }

    static bool HasFlowErrorCode(FaultException<OrganizationServiceFault> ex, string code) =>
        (ex.Message?.Contains(code, StringComparison.Ordinal) ?? false) ||
        (ex.Detail?.Message?.Contains(code, StringComparison.Ordinal) ?? false);

    /// <summary>Matches the dependency-blocked fault the same way orphan cleanup does.</summary>
    internal static bool IsDependencyFault(FaultException<OrganizationServiceFault> ex) =>
        ex.Detail?.ErrorCode == unchecked((int)0x80047002) ||
        (ex.Message?.Contains("depend", StringComparison.OrdinalIgnoreCase) ?? false);
}
