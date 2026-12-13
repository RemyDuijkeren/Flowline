using System.ServiceModel;
using FluentAssertions;
using Flowline.Core.Configure;
using Flowline.Core.Models;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using NSubstitute;
using Xunit;

namespace Flowline.Core.Tests.Configure;

public class ProcessOwnerWriterTests
{
    static readonly Guid NewOwnerId = Guid.NewGuid();
    static readonly Guid OldOwnerId = Guid.NewGuid();
    static readonly EntityReference OldOwner = new("systemuser", OldOwnerId);

    /// <summary>The writes one run made, as "off", "owner" and "on", per process id.</summary>
    sealed class Recorder
    {
        public readonly List<(Guid Id, string Write)> Writes = [];
        public Func<Guid, string, bool> Faults = (_, _) => false;
        public Func<Guid, string, bool> Interrupts = (_, _) => false;
        public int FaultCode = unchecked((int)0x80040220);
        public string FaultMessage = "denied";

        public IEnumerable<string> For(Guid id) => Writes.Where(w => w.Id == id).Select(w => w.Write);
    }

    static (IOrganizationServiceAsync2 Service, Recorder Recorder) Service(bool newOwnerDisabled = false, bool newOwnerExists = true)
    {
        var recorder = new Recorder();
        var service = Substitute.For<IOrganizationServiceAsync2>();
        service.RetrieveMultipleAsync(Arg.Any<QueryExpression>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var query = call.Arg<QueryExpression>();
                var rows = new List<Entity>();
                if (query.EntityName == "systemuser")
                {
                    var byUpn = query.Criteria.Conditions.Any(c => c.AttributeName == "domainname");
                    if (!byUpn || newOwnerExists)
                    {
                        if (byUpn)
                            rows.Add(new Entity("systemuser", NewOwnerId) { ["fullname"] = "Service Flows", ["isdisabled"] = newOwnerDisabled });
                        else
                            rows.Add(new Entity("systemuser", OldOwnerId) { ["fullname"] = "Old Owner", ["isdisabled"] = false });
                    }
                }
                return Task.FromResult(new EntityCollection(rows));
            });
        service.When(s => s.UpdateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                var entity = call.Arg<Entity>();
                var write = entity.Contains("ownerid") ? "owner"
                    : entity.GetAttributeValue<OptionSetValue>("statecode").Value == 1 ? "on" : "off";
                if (recorder.Interrupts(entity.Id, write))
                    throw new OperationCanceledException();
                if (recorder.Faults(entity.Id, write))
                    throw new FaultException<OrganizationServiceFault>(new OrganizationServiceFault { ErrorCode = recorder.FaultCode, Message = recorder.FaultMessage }, recorder.FaultMessage);
                recorder.Writes.Add((entity.Id, write));
            });
        return (service, recorder);
    }

    static InventoryComponent Process(ConfigurableComponentKind kind, string name, bool? enabled, bool suspended = false, EntityReference? owner = null) =>
        new(kind, name, Guid.NewGuid(), enabled, Suspended: suspended, Owner: owner ?? OldOwner);

    static InventoryComponent Flow(string name, bool enabled = true, bool suspended = false, EntityReference? owner = null) =>
        Process(ConfigurableComponentKind.CloudFlow, name, enabled, suspended, owner);

    static InventoryComponent Workflow(string name, bool enabled = true) =>
        Process(ConfigurableComponentKind.Workflow, name, enabled);

    static SettingsDocument Doc(string body = "") =>
        SettingsFileReader.Parse($$"""{ "ProcessOwner": "svc-flows@contoso.com"{{body}} }""");

    static Task<ProcessOwnerWriteResult> Apply(IOrganizationServiceAsync2 service, SettingsDocument document,
        RunMode mode = RunMode.Normal, params InventoryComponent[] components) =>
        ProcessOwnerWriter.ApplyAsync(service, document, new SolutionInventory(components), mode, [], CancellationToken.None);

    // ── Cloud flows: the owner changes, the state never does ─────────────────

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task CloudFlow_AnyState_GetsOnlyAnOwnerWrite(bool enabled, bool suspended)
    {
        var (service, recorder) = Service();
        var flow = Flow("order_processing", enabled, suspended);

        var result = await Apply(service, Doc(), RunMode.Normal, flow);

        recorder.For(flow.Id).Should().Equal("owner");
        result.Outcome!.Reassignments.Should().ContainSingle()
            .Which.Should().Be(new Reassignment(ConfigurableComponentKind.CloudFlow, "order_processing", "Old Owner", ComponentOutcomeKind.Applied, ToOwner: "Service Flows"));
    }

    // ── Classic workflows: off, owner, on ────────────────────────────────────

    [Fact]
    public async Task ActiveClassicWorkflow_Undeclared_IsTurnedOffReassignedAndTurnedBackOn()
    {
        var (service, recorder) = Service();
        var workflow = Workflow("approve_order");

        await Apply(service, Doc(), RunMode.Normal, workflow);

        recorder.For(workflow.Id).Should().Equal("off", "owner", "on");
    }

    [Fact]
    public async Task ActiveClassicWorkflow_Declared_IsLeftOffForTheStateTier()
    {
        var (service, recorder) = Service();
        var workflow = Workflow("approve_order");

        var result = await Apply(service, Doc(""", "Workflows": { "approve_order": true }"""), RunMode.Normal, workflow);

        recorder.For(workflow.Id).Should().Equal("off", "owner");
        result.Inventory.Components.Should().ContainSingle().Which.Enabled.Should().BeFalse(
            "the state tier has to see it off, or it would report the declared-on workflow as unchanged");
    }

    [Fact]
    public async Task DraftClassicWorkflow_GetsOnlyAnOwnerWrite()
    {
        var (service, recorder) = Service();
        var workflow = Workflow("approve_order", enabled: false);

        await Apply(service, Doc(), RunMode.Normal, workflow);

        recorder.For(workflow.Id).Should().Equal("owner");
    }

    // ── What is left alone ───────────────────────────────────────────────────

    [Fact]
    public async Task ProcessAlreadyOwnedByTheDeclaredOwner_IsNotWritten()
    {
        var (service, recorder) = Service();
        var flow = Flow("order_processing", owner: new EntityReference("systemuser", NewOwnerId));

        var result = await Apply(service, Doc(), RunMode.Normal, flow);

        recorder.Writes.Should().BeEmpty();
        result.Outcome!.Reassignments.Should().BeEmpty();
    }

    [Fact]
    public async Task BusinessRule_WithAnotherOwner_IsNeverTouched()
    {
        var (service, recorder) = Service();

        await Apply(service, Doc(), RunMode.Normal, Process(ConfigurableComponentKind.BusinessRule, "contact.Set date", true));

        recorder.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task NoOwnerDeclared_WritesNothing_ButStillHints()
    {
        var (service, recorder) = Service();
        var other = new EntityReference("systemuser", Guid.NewGuid());

        var result = await Apply(service, SettingsFileReader.Parse("{}"), RunMode.Normal,
            Flow("a"), Flow("b", owner: other));

        recorder.Writes.Should().BeEmpty();
        result.Outcome!.HintOwners.Should().HaveCount(2);
    }

    // ── The declared owner can't be used ─────────────────────────────────────

    [Fact]
    public async Task DeclaredOwnerNotFound_ReassignsNothingAndFailsOnce()
    {
        var (service, recorder) = Service(newOwnerExists: false);

        var result = await Apply(service, Doc(), RunMode.Normal, Flow("a"), Workflow("b"));

        recorder.Writes.Should().BeEmpty();
        result.Outcome!.Problem.Should().Be(OwnerProblem.NotFound);
        result.Outcome.Failed.Should().Be(1);
    }

    [Fact]
    public async Task DeclaredOwnerDisabled_ReassignsNothing()
    {
        var (service, recorder) = Service(newOwnerDisabled: true);

        var result = await Apply(service, Doc(), RunMode.Normal, Flow("a"));

        recorder.Writes.Should().BeEmpty();
        result.Outcome!.Problem.Should().Be(OwnerProblem.Disabled);
    }

    // ── One process fails ────────────────────────────────────────────────────

    [Fact]
    public async Task OwnerWriteFails_OnACloudFlow_TheNextProcessIsStillHandled()
    {
        var (service, recorder) = Service();
        var first = Flow("first");
        var second = Flow("second");
        recorder.Faults = (id, write) => id == first.Id && write == "owner";

        var result = await Apply(service, Doc(), RunMode.Normal, first, second);

        recorder.For(first.Id).Should().BeEmpty("the flow keeps its state");
        recorder.For(second.Id).Should().Equal("owner");
        result.Outcome!.Failed.Should().Be(1);
        result.Outcome.Reassignments[0].Detail.Should().Contain("prvChangeOwnerIdOfWorkflow");
    }

    // Seen live: an owner with no security role in the environment is refused with UserNotAssignedRoles.
    [Theory]
    [InlineData(unchecked((int)0x80042F09))]
    [InlineData(unchecked((int)0x80040231))]
    public async Task OwnerWithoutASecurityRole_DetailSaysToGiveItOne(int code)
    {
        var (service, recorder) = Service();
        recorder.FaultCode = code;
        recorder.Faults = (_, write) => write == "owner";

        var result = await Apply(service, Doc(), RunMode.Normal, Flow("a"));

        result.Outcome!.Reassignments.Should().ContainSingle().Which.Detail.Should().Contain("no security role");
    }

    // Seen live: Power Automate refuses a new owner whose license doesn't cover the flow's premium connectors.
    [Fact]
    public async Task FlowServiceRefusesForLicense_DetailNamesTheLicense()
    {
        var (service, recorder) = Service();
        recorder.FaultCode = unchecked((int)0x80060467);
        recorder.FaultMessage = "Flow client error returned with status code \"Forbidden\" and details \"{\"error\":{\"code\":\"MissingAdequateQuotaPolicy\"}}\".";
        recorder.Faults = (_, write) => write == "owner";

        var result = await Apply(service, Doc(), RunMode.Normal, Flow("a"));

        result.Outcome!.Reassignments.Should().ContainSingle().Which.Detail.Should().Contain("license");
    }

    // A missing privilege would otherwise leave every active classic workflow in the solution switched off.
    [Fact]
    public async Task OwnerWriteFails_OnAnActiveUndeclaredWorkflow_ItIsTurnedBackOn()
    {
        var (service, recorder) = Service();
        var workflow = Workflow("approve_order");
        recorder.Faults = (_, write) => write == "owner";

        var result = await Apply(service, Doc(), RunMode.Normal, workflow);

        recorder.For(workflow.Id).Should().Equal("off", "on");
        result.Outcome!.Reassignments.Should().ContainSingle().Which.Outcome.Should().Be(ComponentOutcomeKind.Failed);
    }

    [Fact]
    public async Task TurningBackOnFails_TheWorkflowIsReportedFailedWithTheFix()
    {
        var (service, recorder) = Service();
        var workflow = Workflow("approve_order");
        recorder.Faults = (_, write) => write == "on";

        var result = await Apply(service, Doc(), RunMode.Normal, workflow);

        recorder.For(workflow.Id).Should().Equal("off", "owner");
        var reassignment = result.Outcome!.Reassignments.Should().ContainSingle().Subject;
        reassignment.Outcome.Should().Be(ComponentOutcomeKind.Failed);
        reassignment.Detail.Should().Contain("Act on Behalf of Another User");
    }

    // ── Dry run and the hint after reassignment ──────────────────────────────

    [Fact]
    public async Task DryRun_ListsEveryReassignment_AndWritesNothing()
    {
        var (service, recorder) = Service();

        var result = await Apply(service, Doc(), RunMode.DryRun, Flow("a"), Workflow("b"));

        recorder.Writes.Should().BeEmpty();
        result.Outcome!.Reassignments.Should().HaveCount(2).And.OnlyContain(r => r.Outcome == ComponentOutcomeKind.Applied);
    }

    [Fact]
    public async Task EveryProcessReassigned_LeavesNoHint()
    {
        var (service, _) = Service();

        var result = await Apply(service, Doc(), RunMode.Normal, Flow("a"), Workflow("b"));

        result.Outcome!.HintOwners.Should().BeEmpty();
    }

    [Fact]
    public async Task OneReassignmentFailed_HintNamesTheLeftover()
    {
        var (service, recorder) = Service();
        var stuck = Flow("stuck");
        recorder.Faults = (id, _) => id == stuck.Id;

        var result = await Apply(service, Doc(), RunMode.Normal, stuck, Flow("fine"));

        result.Outcome!.HintOwners.Select(o => o.Name).Should().BeEquivalentTo("Old Owner", "Service Flows");
    }

    [Fact]
    public async Task NoFlowsOrWorkflows_QueriesNothing()
    {
        var (service, _) = Service();

        var result = await Apply(service, Doc(), RunMode.Normal);

        result.Outcome.Should().BeNull();
        await service.DidNotReceiveWithAnyArgs().RetrieveMultipleAsync(default(QueryBase)!, default);
    }

    // ── Classic workflows that must not stay off ─────────────────────────────

    // The state tier skips a name two workflows share, so leaving them off for it would leave them off.
    [Fact]
    public async Task ActiveWorkflows_SharingADeclaredName_AreTurnedBackOnHere()
    {
        var (service, recorder) = Service();
        var first = Workflow("approve_order");
        var second = Workflow("approve_order");

        var result = await Apply(service, Doc(""", "Workflows": { "approve_order": true }"""), RunMode.Normal, first, second);

        recorder.For(first.Id).Should().Equal("off", "owner", "on");
        recorder.For(second.Id).Should().Equal("off", "owner", "on");
        result.Inventory.Components.Should().OnlyContain(c => c.Enabled == true);
    }

    [Fact]
    public async Task InterruptedAfterTurningOff_TurnsItBackOnRecordsItAndRethrows()
    {
        var (service, recorder) = Service();
        var workflow = Workflow("approve_order");
        recorder.Interrupts = (_, write) => write == "owner";
        var reassignments = new List<Reassignment>();

        var act = () => ProcessOwnerWriter.ApplyAsync(service, Doc(), new SolutionInventory([workflow]), RunMode.Normal,
            reassignments, CancellationToken.None);

        await act.Should().ThrowAsync<OperationCanceledException>();
        recorder.For(workflow.Id).Should().Equal("off", "on");
        reassignments.Should().ContainSingle().Which.Detail.Should().Contain("turned back on");
    }

    [Fact]
    public async Task InterruptedAndRestoreFails_SaysItIsOff()
    {
        var (service, recorder) = Service();
        var workflow = Workflow("approve_order");
        recorder.Interrupts = (_, write) => write == "owner";
        recorder.Faults = (_, write) => write == "on";
        var reassignments = new List<Reassignment>();

        var act = () => ProcessOwnerWriter.ApplyAsync(service, Doc(), new SolutionInventory([workflow]), RunMode.Normal,
            reassignments, CancellationToken.None);

        await act.Should().ThrowAsync<OperationCanceledException>();
        reassignments.Should().ContainSingle().Which.Detail.Should().Contain("It's off");
    }

    [Fact]
    public async Task OwnerWriteAndTurningBackOnBothFail_DetailSaysItIsOff()
    {
        var (service, recorder) = Service();
        var workflow = Workflow("approve_order");
        recorder.Faults = (_, write) => write is "owner" or "on";

        var result = await Apply(service, Doc(), RunMode.Normal, workflow);

        recorder.For(workflow.Id).Should().Equal("off");
        result.Outcome!.Reassignments.Should().ContainSingle().Which.Detail.Should().Contain("also off");
        result.Inventory.Components.Should().ContainSingle().Which.Enabled.Should().BeFalse();
    }

    [Fact]
    public async Task TurningOffFails_NothingElseIsWritten()
    {
        var (service, recorder) = Service();
        var workflow = Workflow("approve_order");
        recorder.Faults = (_, write) => write == "off";

        var result = await Apply(service, Doc(), RunMode.Normal, workflow);

        recorder.Writes.Should().BeEmpty();
        result.Outcome!.Reassignments.Should().ContainSingle().Which.Outcome.Should().Be(ComponentOutcomeKind.Failed);
        result.Inventory.Components.Should().ContainSingle().Which.Enabled.Should().BeTrue();
    }
}
