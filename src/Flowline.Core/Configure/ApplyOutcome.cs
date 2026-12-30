namespace Flowline.Core.Configure;

/// <summary>Everything one apply run did, and the exit code that follows from it.</summary>
/// <param name="Components">Per-component outcomes, in the order they were attempted.</param>
/// <param name="Undeclared">
/// Solution components in the covered classes the file does not name (R9). A warning only — the file is a
/// partial declaration, so not naming a component is a legitimate choice, not an error.
/// </param>
/// <param name="Cancelled">
/// Whether the run was interrupted before it worked through the file. The components it did reach are still
/// reported, because those were already written to a live environment.
/// </param>
/// <param name="Ownership">
/// What the owner tier did, or <c>null</c> when the solution has no cloud flow or classic workflow.
/// </param>
/// <param name="EmptyConnectionIds">
/// Connection references the file declares with an empty <c>ConnectionId</c>. Left untouched, so this is a
/// warning, not a failure.
/// </param>
public sealed record ApplyOutcome(
    IReadOnlyList<ComponentOutcome> Components,
    IReadOnlyList<InventoryComponent> Undeclared,
    bool Cancelled = false,
    bool ReportOnly = false,
    IReadOnlyList<PublishFailure>? PublishFailures = null,
    OwnershipOutcome? Ownership = null,
    IReadOnlyList<EmptyConnectionId>? EmptyConnectionIds = null)
{
    /// <summary>Components whose declared state was written.</summary>
    public int Applied => Components.Count(c => c.Outcome == ComponentOutcomeKind.Applied);

    /// <summary>Components already in their declared state.</summary>
    public int Unchanged => Components.Count(c => c.Outcome == ComponentOutcomeKind.Unchanged);

    /// <summary>Components the file names that the target does not hold.</summary>
    public int Skipped => Components.Count(c => c.Outcome == ComponentOutcomeKind.Skipped);

    /// <summary>Components Dataverse refused.</summary>
    public int Failed => Components.Count(c => c.Outcome == ComponentOutcomeKind.Failed);

    /// <summary>Tables whose form changes need a publish before an app shows them (KTD30).</summary>
    /// <remarks>
    /// A form's activation is a customization, so the write lands and the app keeps showing the old state
    /// until the table is published. The run publishes these itself: a command whose whole purpose is
    /// making a form change take effect would otherwise leave it not taking effect. See
    /// <see cref="CustomizationPublisher"/> for why the table is the smallest scope available.
    ///
    /// A view needs no publish, so it never appears here.
    /// </remarks>
    public IReadOnlyList<string> TablesNeedingPublish =>
        ReportOnly
            // A dry run wrote nothing, so nothing is pending. Answered here rather than left to each
            // caller: the property promises "written but not yet visible", and a caller that forgot to
            // guard would have a preview tell someone to publish a change that never happened.
            ? []
            : [.. Components
            .Where(c => c is { Kind: ConfigurableComponentKind.Form, Outcome: ComponentOutcomeKind.Applied })
            .Select(c => c.Table)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// The exit code this run returns (KTD1).
    /// </summary>
    /// <remarks>
    /// Precedence matches deploy's post-import resolution so 18 and 19 mean the same thing in both commands:
    /// a failure outranks an inconclusive result.
    ///
    /// <see cref="ExitCode.PartialSuccess"/> covers both some-failed and all-failed. The recovery is the same
    /// either way — fix the cause and re-run, which R6 makes safe — so a separate code would buy no distinct
    /// action while permanently widening a published contract. The counts carry the difference instead.
    ///
    /// An all-skipped run compared nothing, so it is not a pass signal (<see cref="ExitCode.Inconclusive"/>).
    /// That holds under dry-run too: a dry run that matched no component is exactly the wrong-file or
    /// wrong-environment case worth catching, and reporting success there would make the preflight useless
    /// (KTD11).
    /// </remarks>
    public ExitCode ExitCode
    {
        get
        {
            // An interrupted run outranks everything below it: whatever the components it reached did, the
            // file was not worked through, so neither success nor a component-level verdict describes it.
            if (Cancelled) return ExitCode.Cancelled;
            if (Failed > 0 || Ownership?.Failed > 0) return ExitCode.PartialSuccess;
            if (Components.Count > 0 && Skipped == Components.Count && !(Ownership?.Reassigned > 0)) return ExitCode.Inconclusive;
            return ExitCode.Success;
        }
    }

    /// <summary>
    /// The one summary line every run ends with (R11a).
    /// </summary>
    /// <remarks>
    /// This is what carries the information the exit code deliberately drops — an operator or an agent
    /// reading only the code cannot tell one failed component from every component failing. Names appear on
    /// their own lines elsewhere; R10a's opacity covers values, never names or counts.
    /// </remarks>
    public string SummaryLine() =>
        $"{Applied} applied, {Unchanged} unchanged, {Skipped} skipped, {Failed + (Ownership?.Failed ?? 0)} failed, {Undeclared.Count} undeclared"
        // Only when there was something to reassign, so a run without an owner reads exactly as before.
        + (Ownership is { Reassignments.Count: > 0 } ? $", {Ownership.Reassigned} reassigned" : "");

    // "undeclared" counts what an operator would act on, not everything the file omits -- see
    // ConfigureApplyService.Undeclared. A file is a partial declaration, so most of a solution being
    // absent from it is normal, and reporting that on every run taught people to skip the line.
}

/// <summary>A connection reference whose file entry has no connection id, and whether it is bound anyway.</summary>
public sealed record EmptyConnectionId(string Name, bool HasBinding);
