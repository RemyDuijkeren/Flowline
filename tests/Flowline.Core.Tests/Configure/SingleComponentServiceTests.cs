using FluentAssertions;
using Flowline.Core;
using Flowline.Core.Configure;
using Flowline.Core.Models;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using NSubstitute;
using Xunit;

namespace Flowline.Core.Tests.Configure;

public class SingleComponentServiceTests
{
    /// <summary>A service whose environment-variable value-row lookup returns nothing unless a value is given.</summary>
    static IOrganizationServiceAsync2 Service(string? environmentVariableValue = null)
    {
        var service = Substitute.For<IOrganizationServiceAsync2>();
        var rows = new EntityCollection();

        if (environmentVariableValue is not null)
            rows.Entities.Add(new Entity("environmentvariablevalue", Guid.NewGuid()) { ["value"] = environmentVariableValue });

        service.RetrieveMultipleAsync(Arg.Any<QueryExpression>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(rows));

        return service;
    }

    static InventoryComponent Flow(string name, bool enabled, bool suspended = false) =>
        new(ConfigurableComponentKind.CloudFlow, name, Guid.NewGuid(), enabled, Suspended: suspended);

    static InventoryComponent Workflow(string name, bool enabled) =>
        new(ConfigurableComponentKind.Workflow, name, Guid.NewGuid(), enabled);

    static InventoryComponent Variable(string name) =>
        new(ConfigurableComponentKind.EnvironmentVariable, name, Guid.NewGuid(), null);

    static InventoryComponent Reference(string name, string? connectionId) =>
        new(ConfigurableComponentKind.ConnectionReference, name, Guid.NewGuid(), null, CurrentValue: connectionId);

    // A name matching one flow returns its current state on a read.
    [Fact]
    public async Task ReadOrWriteState_NameMatchesOneFlow_ReturnsCurrentStateOnRead()
    {
        var inventory = new SolutionInventory([Flow("order_processing", enabled: true)]);

        var outcome = await SingleComponentService.ReadOrWriteStateAsync(
            Service(), inventory, [ConfigurableComponentKind.CloudFlow], "order_processing",
            desiredEnabled: null, RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Read);
        outcome.PriorEnabled.Should().BeTrue();
    }

    // A name matching nothing returns not-found, and the message names the unique-name key.
    [Fact]
    public async Task ReadOrWriteState_NoMatch_ThrowsNotFoundNamingTheSearchedName()
    {
        var inventory = new SolutionInventory([]);

        var act = async () => await SingleComponentService.ReadOrWriteStateAsync(
            Service(), inventory, [ConfigurableComponentKind.CloudFlow], "missing_flow",
            desiredEnabled: null, RunMode.Normal, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<FlowlineException>()).Which;
        thrown.ExitCode.Should().Be(ExitCode.NotFound);
        thrown.Message.Should().Contain("missing_flow");

        // R11/KTD9: naming the key is the point. A display name is what the operator has in front of them
        // in the maker portal, and it is the one thing that will never match — so a message that does not
        // say which key was searched sends them back to retype the same wrong name.
        thrown.Message.Should().Contain("unique name").And.Contain("display name");
    }

    // Each kind is addressed by a different column, so the message has to name the right one.
    [Fact]
    public async Task ReadOrWriteValue_NoMatch_NamesTheKeyThatKindIsAddressedBy()
    {
        var inventory = new SolutionInventory([]);

        var act = async () => await SingleComponentService.ReadOrWriteValueAsync(
            Service(), inventory, [ConfigurableComponentKind.EnvironmentVariable], "contoso_Missing",
            desiredValue: null, RunMode.Normal, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<FlowlineException>()).Which;
        thrown.Message.Should().Contain("environment variable").And.Contain("schema name");
    }

    // AE3: an address matching two components fails, names both, and changes nothing.
    [Fact]
    public async Task ReadOrWriteState_NameMatchesTwoWorkflows_ThrowsValidationFailedNamingBoth()
    {
        var inventory = new SolutionInventory(
        [
            Workflow("Escalate case", true),
            Workflow("Escalate case", false),
        ]);

        var act = async () => await SingleComponentService.ReadOrWriteStateAsync(
            Service(), inventory, [ConfigurableComponentKind.Workflow], "Escalate case",
            desiredEnabled: false, RunMode.Normal, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<FlowlineException>()).Which;
        thrown.ExitCode.Should().Be(ExitCode.ValidationFailed);
        thrown.Message.Should().Contain("2 components");
    }

    // Matching is case-insensitive on the addressing key.
    [Fact]
    public async Task ReadOrWriteState_NameDiffersOnlyInCase_StillMatches()
    {
        var inventory = new SolutionInventory([Flow("order_processing", enabled: false)]);

        var outcome = await SingleComponentService.ReadOrWriteStateAsync(
            Service(), inventory, [ConfigurableComponentKind.CloudFlow], "ORDER_PROCESSING",
            desiredEnabled: null, RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Read);
    }

    // AE4: setting an environment variable value inline changes the value in the target and leaves every
    // other component alone — proven here by asserting exactly one write reaches the right table and row.
    [Fact]
    public async Task ReadOrWriteValue_WriteToEnvironmentVariable_ChangesOnlyThatVariable()
    {
        var component = Variable("cr123_ApiUrl");
        var inventory = new SolutionInventory([component, Variable("cr123_Other")]);
        var service = Service();

        var outcome = await SingleComponentService.ReadOrWriteValueAsync(
            service, inventory, [ConfigurableComponentKind.EnvironmentVariable], "cr123_ApiUrl",
            desiredValue: "https://example.invalid", RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Applied);
        await service.Received(1).CreateAsync(
            Arg.Is<Entity>(e => e.LogicalName == "environmentvariablevalue" &&
                e.GetAttributeValue<EntityReference>("environmentvariabledefinitionid").Id == component.Id),
            Arg.Any<CancellationToken>());
    }

    // A write to a connection reference binds it and leaves other components untouched.
    [Fact]
    public async Task ReadOrWriteValue_WriteToConnectionReference_BindsAndLeavesOthersUntouched()
    {
        var component = Reference("cr123_shared_dataverse", connectionId: "old-connection");
        var inventory = new SolutionInventory([component, Reference("cr123_other", "unrelated")]);
        var service = Service();

        var outcome = await SingleComponentService.ReadOrWriteValueAsync(
            service, inventory, [ConfigurableComponentKind.ConnectionReference], "cr123_shared_dataverse",
            desiredValue: "new-connection", RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Applied);
        await service.Received(1).UpdateAsync(
            Arg.Is<Entity>(e => e.Id == component.Id && e.LogicalName == "connectionreference"),
            Arg.Any<CancellationToken>());
    }

    // KTD9: an empty --value is a deliberate request, not an omission, and is refused rather than written.
    [Fact]
    public async Task ReadOrWriteValue_EmptyValue_IsRefusedAndNoWriteReachesDataverse()
    {
        var inventory = new SolutionInventory([Variable("cr123_ApiUrl")]);
        var service = Service();

        var outcome = await SingleComponentService.ReadOrWriteValueAsync(
            service, inventory, [ConfigurableComponentKind.EnvironmentVariable], "cr123_ApiUrl",
            desiredValue: "", RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Skipped);
        await service.DidNotReceive().UpdateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
        await service.DidNotReceive().CreateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
    }

    // "null" clears an environment variable: its value row goes, so the default applies.
    [Fact]
    public async Task ReadOrWriteValue_NullOnEnvironmentVariable_DeletesTheValueRow()
    {
        var inventory = new SolutionInventory([Variable("cr123_ApiUrl")]);
        var service = Service(environmentVariableValue: "https://old");

        var outcome = await SingleComponentService.ReadOrWriteValueAsync(
            service, inventory, [ConfigurableComponentKind.EnvironmentVariable], "cr123_ApiUrl",
            desiredValue: SingleComponentService.ClearValue, RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Applied);
        outcome.Detail.Should().Be(ComponentValueWriter.ClearedDetail);
        await service.Received(1).DeleteAsync("environmentvariablevalue", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await service.DidNotReceive().CreateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
    }

    // A variable with no value row is already at its default, so there is nothing to clear.
    [Fact]
    public async Task ReadOrWriteValue_NullOnVariableWithoutAValue_IsUnchanged()
    {
        var inventory = new SolutionInventory([Variable("cr123_ApiUrl")]);

        var outcome = await SingleComponentService.ReadOrWriteValueAsync(
            Service(), inventory, [ConfigurableComponentKind.EnvironmentVariable], "cr123_ApiUrl",
            desiredValue: SingleComponentService.ClearValue, RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Unchanged);
    }

    // A connection reference has no default to fall back to, so "null" is refused rather than written.
    [Fact]
    public async Task ReadOrWriteValue_NullOnConnectionReference_IsRefused()
    {
        var inventory = new SolutionInventory([Reference("cr123_shared_dataverse", "bound")]);
        var service = Service();

        var outcome = await SingleComponentService.ReadOrWriteValueAsync(
            service, inventory, [ConfigurableComponentKind.ConnectionReference], "cr123_shared_dataverse",
            desiredValue: SingleComponentService.ClearValue, RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Skipped);
        await service.DidNotReceive().UpdateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
    }

    // A dry run returns the same outcome as a write and issues no update request.
    [Fact]
    public async Task ReadOrWriteState_DryRun_ReturnsSameOutcomeAsAWriteAndIssuesNoUpdate()
    {
        var inventory = new SolutionInventory([Flow("order_processing", enabled: false)]);
        var service = Service();

        var outcome = await SingleComponentService.ReadOrWriteStateAsync(
            service, inventory, [ConfigurableComponentKind.CloudFlow], "order_processing",
            desiredEnabled: true, RunMode.DryRun, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Applied);
        await service.DidNotReceive().UpdateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
    }

    // An environment variable's value lives in its own row, so a read needs the further lookup the inventory
    // deliberately skips.
    [Fact]
    public async Task ReadOrWriteValue_ReadOnEnvironmentVariable_ReadsTheValueRow()
    {
        var inventory = new SolutionInventory([Variable("cr123_ApiUrl")]);
        var service = Service(environmentVariableValue: "https://api.contoso.com");

        var outcome = await SingleComponentService.ReadOrWriteValueAsync(
            service, inventory, [ConfigurableComponentKind.EnvironmentVariable], "cr123_ApiUrl",
            desiredValue: null, RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Read);
        outcome.PriorValue.Should().Be("https://api.contoso.com");
    }

    // A connection reference's current binding is already on the inventory row, so a read needs no further query.
    [Fact]
    public async Task ReadOrWriteValue_ReadOnConnectionReference_UsesTheInventoryValue()
    {
        var inventory = new SolutionInventory([Reference("cr123_shared_dataverse", "bound-connection")]);
        var service = Service();

        var outcome = await SingleComponentService.ReadOrWriteValueAsync(
            service, inventory, [ConfigurableComponentKind.ConnectionReference], "cr123_shared_dataverse",
            desiredValue: null, RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Read);
        outcome.PriorValue.Should().Be("bound-connection");
    }

    // KTD7: a suspended flow addressed with off must still be written — this pins that the caller-supplied
    // suspended flag actually reaches ComponentStateWriter through this service.
    [Fact]
    public async Task ReadOrWriteState_SuspendedFlowAddressedOff_WritesAndReportsItHadBeenSuspended()
    {
        var inventory = new SolutionInventory([Flow("Nightly reconciliation", enabled: false, suspended: true)]);
        var service = Service();

        var outcome = await SingleComponentService.ReadOrWriteStateAsync(
            service, inventory, [ConfigurableComponentKind.CloudFlow], "Nightly reconciliation",
            desiredEnabled: false, RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Applied);
        outcome.WasSuspended.Should().BeTrue();
        await service.Received(1).UpdateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
    }

    // ── One round trip per write ─────────────────────────────────────────────

    // An environment variable's value costs a Dataverse query, and the writer already runs one to decide
    // changed-versus-unchanged. Reading it again up front billed every write for two where one does, and
    // no write outcome ever reported the value it fetched.
    [Fact]
    public async Task ReadOrWriteValue_WritingAVariable_QueriesTheValueRowOnlyOnce()
    {
        var inventory = new SolutionInventory([Variable("cr123_ApiUrl")]);
        var service = Service(environmentVariableValue: "old");

        await SingleComponentService.ReadOrWriteValueAsync(
            service, inventory, [ConfigurableComponentKind.EnvironmentVariable], "cr123_ApiUrl",
            desiredValue: "new", RunMode.Normal, CancellationToken.None);

        await service.Received(1).RetrieveMultipleAsync(Arg.Any<QueryExpression>(), Arg.Any<CancellationToken>());
    }

    // A refusal reaches Dataverse not at all: the answer does not depend on what is currently there.
    [Fact]
    public async Task ReadOrWriteValue_RefusingAnEmptyValue_QueriesNothing()
    {
        var inventory = new SolutionInventory([Variable("cr123_ApiUrl")]);
        var service = Service(environmentVariableValue: "old");

        var outcome = await SingleComponentService.ReadOrWriteValueAsync(
            service, inventory, [ConfigurableComponentKind.EnvironmentVariable], "cr123_ApiUrl",
            desiredValue: "", RunMode.Normal, CancellationToken.None);

        outcome.Action.Should().Be(SingleComponentActionKind.Skipped);
        await service.DidNotReceive().RetrieveMultipleAsync(Arg.Any<QueryExpression>(), Arg.Any<CancellationToken>());
    }

    // ── KTD25: one command spans several classes ─────────────────────────────

    // A cloud flow and a classic workflow can share a unique name. Until one command looked at both,
    // nothing would ever have seen the collision; now the run has to stop and say which is which.
    [Fact]
    public async Task AName_MatchingTwoClasses_FailsNamingBothAndTheirTypes()
    {
        var inventory = new SolutionInventory([
            new InventoryComponent(ConfigurableComponentKind.CloudFlow, "Reconcile", Guid.NewGuid(), true),
            new InventoryComponent(ConfigurableComponentKind.Workflow, "Reconcile", Guid.NewGuid(), true),
        ]);

        var act = async () => await SingleComponentService.ReadOrWriteStateAsync(
            Service(), inventory, ConfigurableComponentKinds.WithState, "Reconcile",
            desiredEnabled: null, RunMode.Normal, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<FlowlineException>()).Which;
        thrown.ExitCode.Should().Be(ExitCode.ValidationFailed);
        thrown.Message.Should().Contain("cloud flow").And.Contain("classic workflow").And.Contain("--type");
    }

    // Which is what --type is for: narrowing to one class resolves the same name cleanly.
    [Fact]
    public async Task TheSameName_NarrowedToOneClass_Resolves()
    {
        var flow = new InventoryComponent(ConfigurableComponentKind.CloudFlow, "Reconcile", Guid.NewGuid(), true);
        var inventory = new SolutionInventory([
            flow,
            new InventoryComponent(ConfigurableComponentKind.Workflow, "Reconcile", Guid.NewGuid(), false),
        ]);

        var outcome = await SingleComponentService.ReadOrWriteStateAsync(
            Service(), inventory, [ConfigurableComponentKind.CloudFlow], "Reconcile",
            desiredEnabled: null, RunMode.Normal, CancellationToken.None);

        outcome.Component.Id.Should().Be(flow.Id);
        outcome.PriorEnabled.Should().BeTrue();
    }

    // A name unique across the classes searched needs no narrowing at all, which is the common case and
    // the whole reason the kind stopped being a command.
    [Fact]
    public async Task ANameUniqueAcrossClasses_ResolvesWithoutANarrowingType()
    {
        var rule = new InventoryComponent(
            ConfigurableComponentKind.BusinessRule, "contoso_ShowHideRit", Guid.NewGuid(), true);
        var inventory = new SolutionInventory([rule, Flow("order_processing", enabled: true)]);

        var outcome = await SingleComponentService.ReadOrWriteStateAsync(
            Service(), inventory, ConfigurableComponentKinds.WithState, "contoso_ShowHideRit",
            desiredEnabled: null, RunMode.Normal, CancellationToken.None);

        outcome.Component.Kind.Should().Be(ConfigurableComponentKind.BusinessRule);
    }

    // The not-found message has to name what was actually searched, not one class of several.
    [Fact]
    public async Task NotFoundAcrossClasses_NamesEveryClassItLookedIn()
    {
        var inventory = new SolutionInventory([Flow("order_processing", enabled: true)]);

        var act = async () => await SingleComponentService.ReadOrWriteValueAsync(
            Service(), inventory, ConfigurableComponentKinds.WithValue, "contoso_Missing",
            desiredValue: null, RunMode.Normal, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<FlowlineException>()).Which;
        thrown.ExitCode.Should().Be(ExitCode.NotFound);
        thrown.Message.Should().Contain("environment variable").And.Contain("connection reference");
        // The two value classes address on different columns, so a caller that did not narrow gets both.
        thrown.Message.Should().Contain("schema name").And.Contain("logical name");
    }

    // Two components of one class can share a name too, not just two classes. Addressing by name has to
    // stop; addressing a component someone already picked must not, because the pick resolved it.
    [Fact]
    public async Task AResolvedComponent_IsNeverReResolvedAndSoIsNeverAmbiguous()
    {
        var chosen = new InventoryComponent(
            ConfigurableComponentKind.CloudFlow, "Reconcile", Guid.NewGuid(), false);
        var twin = new InventoryComponent(
            ConfigurableComponentKind.CloudFlow, "Reconcile", Guid.NewGuid(), false);
        var inventory = new SolutionInventory([chosen, twin]);

        var byName = async () => await SingleComponentService.ReadOrWriteStateAsync(
            Service(), inventory, [ConfigurableComponentKind.CloudFlow], "Reconcile",
            desiredEnabled: null, RunMode.Normal, CancellationToken.None);

        (await byName.Should().ThrowAsync<FlowlineException>()).Which.ExitCode
            .Should().Be(ExitCode.ValidationFailed);

        var outcome = await SingleComponentService.ReadOrWriteStateAsync(
            Service(), chosen, desiredEnabled: null, RunMode.Normal, CancellationToken.None);

        outcome.Component.Id.Should().Be(chosen.Id);
    }
}
