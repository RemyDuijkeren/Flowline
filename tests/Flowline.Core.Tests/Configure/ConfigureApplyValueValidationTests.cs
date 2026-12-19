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

/// <summary>
/// An environment variable value in the settings file reads the way pac reads it: empty and missing are
/// errors, whitespace is a value, and <c>null</c> is Flowline's own way to clear one.
/// </summary>
public class ConfigureApplyValueValidationTests
{
    const string File = "deploymentSettings.test.json";

    static IOrganizationServiceAsync2 Service(params Entity[] valueRows)
    {
        var service = Substitute.For<IOrganizationServiceAsync2>();
        service.RetrieveMultipleAsync(Arg.Any<QueryExpression>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new EntityCollection(valueRows.ToList())));
        return service;
    }

    static Entity ValueRow(string value) =>
        new("environmentvariablevalue", Guid.NewGuid()) { ["value"] = value };

    static InventoryComponent Variable(string name) =>
        new(ConfigurableComponentKind.EnvironmentVariable, name, Guid.NewGuid(), null);

    static InventoryComponent Reference(string name, string? currentConnectionId = null) =>
        new(ConfigurableComponentKind.ConnectionReference, name, Guid.NewGuid(), null, CurrentValue: currentConnectionId);

    static SettingsDocument Document(string json) => SettingsFileReader.Parse(json);

    static Task<ApplyOutcome> Apply(IOrganizationServiceAsync2 service, string json, SolutionInventory inventory,
        RunMode mode = RunMode.Normal) =>
        new ConfigureApplyService().ApplyAsync(service, Document(json), inventory, mode, CancellationToken.None, File);

    static async Task NothingWritten(IOrganizationServiceAsync2 service)
    {
        await service.DidNotReceive().CreateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
        await service.DidNotReceive().UpdateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
        await service.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    // What `pac solution create-settings` writes for a variable that has a default.
    const string UneditedTemplate = """
        { "EnvironmentVariables": [ { "SchemaName": "flcr_Url", "Value": "" } ] }
        """;

    [Fact]
    public void Offline_EmptyValue_IsConfigInvalidNamingTheVariableAndTheFile()
    {
        var act = () => ConfigureApplyService.ValidateDeclaredValues(Document(UneditedTemplate), File);

        var ex = act.Should().Throw<FlowlineException>().Which;
        ex.ExitCode.Should().Be(ExitCode.ConfigInvalid);
        ex.Message.Should().Contain("flcr_Url").And.Contain(File);
    }

    [Fact]
    public async Task Apply_EmptyValue_FailsAndWritesNothing()
    {
        var service = Service();

        var act = () => Apply(service, UneditedTemplate, new SolutionInventory([Variable("flcr_Url")]));

        (await act.Should().ThrowAsync<FlowlineException>()).Which.ExitCode.Should().Be(ExitCode.ConfigInvalid);
        await NothingWritten(service);
    }

    [Fact]
    public async Task Apply_EmptyValueUnderDryRun_RaisesTheSameError()
    {
        var act = () => Apply(Service(), UneditedTemplate, new SolutionInventory([Variable("flcr_Url")]), RunMode.DryRun);

        (await act.Should().ThrowAsync<FlowlineException>()).Which.ExitCode.Should().Be(ExitCode.ConfigInvalid);
    }

    [Fact]
    public void Offline_MissingValueKey_IsConfigInvalid()
    {
        var act = () => ConfigureApplyService.ValidateDeclaredValues(
            Document("""{ "EnvironmentVariables": [ { "SchemaName": "flcr_Url" } ] }"""), File);

        var ex = act.Should().Throw<FlowlineException>().Which;
        ex.ExitCode.Should().Be(ExitCode.ConfigInvalid);
        ex.Message.Should().Contain("flcr_Url");
    }

    [Fact]
    public void Offline_NullConnectionId_IsConfigInvalid()
    {
        var act = () => ConfigureApplyService.ValidateDeclaredValues(
            Document("""{ "ConnectionReferences": [ { "LogicalName": "flcr_dataverse", "ConnectionId": null } ] }"""), File);

        var ex = act.Should().Throw<FlowlineException>().Which;
        ex.ExitCode.Should().Be(ExitCode.ConfigInvalid);
        ex.Message.Should().Contain("flcr_dataverse");
    }

    [Fact]
    public void Offline_SeveralOffendingEntries_AreAllNamedInOneMessage()
    {
        var act = () => ConfigureApplyService.ValidateDeclaredValues(Document("""
            {
              "EnvironmentVariables": [
                { "SchemaName": "flcr_A", "Value": "" },
                { "SchemaName": "flcr_B" },
                { "SchemaName": "flcr_Fine", "Value": "x" }
              ],
              "ConnectionReferences": [ { "LogicalName": "flcr_cr", "ConnectionId": null } ]
            }
            """), File);

        var message = act.Should().Throw<FlowlineException>().Which.Message;
        message.Should().Contain("flcr_A").And.Contain("flcr_B").And.Contain("flcr_cr").And.NotContain("flcr_Fine");
    }

    [Fact]
    public void Offline_NullValueAndWhitespaceValue_AreNotErrors()
    {
        var act = () => ConfigureApplyService.ValidateDeclaredValues(Document("""
            {
              "EnvironmentVariables": [
                { "SchemaName": "flcr_Clear", "Value": null },
                { "SchemaName": "flcr_Space", "Value": " " }
              ]
            }
            """), File);

        act.Should().NotThrow();
    }

    [Fact]
    public async Task Apply_EntryDeleted_LeavesTheVariableUntouched()
    {
        var service = Service();

        var outcome = await Apply(service, """{ "EnvironmentVariables": [] }""",
            new SolutionInventory([Variable("flcr_Url")]));

        outcome.Components.Should().BeEmpty();
        await NothingWritten(service);
    }

    [Fact]
    public async Task Apply_WhitespaceValue_IsWrittenAsGivenAndASecondApplyChangesNothing()
    {
        const string json = """{ "EnvironmentVariables": [ { "SchemaName": "flcr_Url", "Value": " " } ] }""";
        var inventory = new SolutionInventory([Variable("flcr_Url")]);

        var first = Service();
        (await Apply(first, json, inventory)).Applied.Should().Be(1);
        await first.Received(1).CreateAsync(
            Arg.Is<Entity>(e => e.GetAttributeValue<string>("value") == " "), Arg.Any<CancellationToken>());

        var second = Service(ValueRow(" "));
        var outcome = await Apply(second, json, inventory);

        outcome.Unchanged.Should().Be(1);
        outcome.Applied.Should().Be(0);
        await NothingWritten(second);
    }

    [Fact]
    public async Task Apply_EmptyConnectionId_KeepsTheBindingAndWarnsWithoutFailing()
    {
        var service = Service();
        const string json = """
            { "ConnectionReferences": [ { "LogicalName": "flcr_bound", "ConnectionId": "" },
                                        { "LogicalName": "flcr_unbound", "ConnectionId": "" } ] }
            """;

        var outcome = await Apply(service, json,
            new SolutionInventory([Reference("flcr_bound", "conn-1"), Reference("flcr_unbound")]));

        outcome.EmptyConnectionIds.Should().BeEquivalentTo(
            [new EmptyConnectionId("flcr_bound", HasBinding: true), new EmptyConnectionId("flcr_unbound", HasBinding: false)]);
        outcome.ExitCode.Should().Be(ExitCode.Success);
        await NothingWritten(service);
    }

    [Fact]
    public async Task Apply_DeclaredEntriesNotInTheSolution_FailBeforeAnyWriteNamingEach()
    {
        var service = Service();
        const string json = """
            {
              "EnvironmentVariables": [
                { "SchemaName": "flcr_Url", "Value": "https://x.invalid" },
                { "SchemaName": "flcr_Nope", "Value": "x" }
              ],
              "ConnectionReferences": [ { "LogicalName": "flcr_gone", "ConnectionId": "abc" } ]
            }
            """;

        var act = () => Apply(service, json, new SolutionInventory([Variable("flcr_Url")]));

        var ex = (await act.Should().ThrowAsync<FlowlineException>()).Which;
        ex.ExitCode.Should().Be(ExitCode.ValidationFailed);
        ex.Message.Should().Contain("flcr_Nope").And.Contain("flcr_gone").And.Contain(File).And.NotContain("flcr_Url");
        await NothingWritten(service);
    }

    [Fact]
    public async Task Apply_NullValueForAVariableNotInTheSolution_IsValidationFailed()
    {
        var act = () => Apply(Service(), """{ "EnvironmentVariables": [ { "SchemaName": "flcr_Nope", "Value": null } ] }""",
            new SolutionInventory([]));

        (await act.Should().ThrowAsync<FlowlineException>()).Which.ExitCode.Should().Be(ExitCode.ValidationFailed);
    }

    [Fact]
    public async Task Apply_OfflineErrorsComeBeforeNotInSolutionErrors()
    {
        var act = () => Apply(Service(), """
            { "EnvironmentVariables": [ { "SchemaName": "flcr_Nope", "Value": "x" }, { "SchemaName": "flcr_Url", "Value": "" } ] }
            """, new SolutionInventory([Variable("flcr_Url")]));

        (await act.Should().ThrowAsync<FlowlineException>()).Which.ExitCode.Should().Be(ExitCode.ConfigInvalid);
    }

    [Fact]
    public async Task Apply_NotInSolutionUnderDryRun_RaisesTheSameError()
    {
        var act = () => Apply(Service(), """{ "EnvironmentVariables": [ { "SchemaName": "flcr_Nope", "Value": "x" } ] }""",
            new SolutionInventory([]), RunMode.DryRun);

        (await act.Should().ThrowAsync<FlowlineException>()).Which.ExitCode.Should().Be(ExitCode.ValidationFailed);
    }

    const string ClearJson = """{ "EnvironmentVariables": [ { "SchemaName": "flcr_Url", "Value": null } ] }""";

    [Fact]
    public async Task Apply_NullValue_DeletesTheValueRowAndASecondApplyChangesNothing()
    {
        var row = ValueRow("old");
        var inventory = new SolutionInventory([Variable("flcr_Url")]);
        var first = Service(row);

        var outcome = await Apply(first, ClearJson, inventory);

        outcome.Applied.Should().Be(1);
        outcome.Components.Single().Detail.Should().Be("cleared");
        await first.Received(1).DeleteAsync("environmentvariablevalue", row.Id, Arg.Any<CancellationToken>());

        var second = Service();
        var again = await Apply(second, ClearJson, inventory);

        again.Unchanged.Should().Be(1);
        again.Applied.Should().Be(0);
        await NothingWritten(second);
    }

    [Fact]
    public async Task Apply_NullValueUnderDryRun_ReportsWouldClearAndDeletesNothing()
    {
        var service = Service(ValueRow("old"));

        var outcome = await Apply(service, ClearJson, new SolutionInventory([Variable("flcr_Url")]), RunMode.DryRun);

        outcome.Components.Single().Should().Match<ComponentOutcome>(c =>
            c.Outcome == ComponentOutcomeKind.Applied && c.Detail == "would clear");
        await NothingWritten(service);
    }

    [Fact]
    public async Task Apply_NullValueOnADataverseStoredSecret_IsCleared()
    {
        var service = Service(ValueRow("old"));
        var secret = new InventoryComponent(ConfigurableComponentKind.EnvironmentVariable, "flcr_Url", Guid.NewGuid(), null,
            Type: ConfigurePullService.SecretType, SecretStore: 1);

        var outcome = await Apply(service, ClearJson, new SolutionInventory([secret]));

        outcome.Components.Single().Should().Match<ComponentOutcome>(c =>
            c.Outcome == ComponentOutcomeKind.Applied && c.Detail == "cleared");
    }

    [Theory]
    [InlineData("""{ "SchemaName": "flcr_Url" }""", false)]
    [InlineData("""{ "SchemaName": "flcr_Url", "Value": null }""", true)]
    [InlineData("""{ "SchemaName": "flcr_Url", "Value": "x" }""", true)]
    [InlineData("""{ "SchemaName": "flcr_Url", "Value": "" }""", false)]
    public void WouldOverride_ReadsMissingNullAndTextDifferently(string entry, bool expected) =>
        ConfigureApplyService.WouldOverride(
                Document($$"""{ "EnvironmentVariables": [ {{entry}} ] }"""),
                ConfigurableComponentKind.EnvironmentVariable, "flcr_Url", writtenValue: "https://written.invalid")
            .Should().Be(expected);
}
