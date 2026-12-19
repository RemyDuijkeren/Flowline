using FluentAssertions;
using Flowline.Core.Configure;
using Flowline.Core.Models;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using NSubstitute;
using Xunit;

namespace Flowline.Core.Tests.Configure;

public class ConfigurePullServiceTests
{
    /// <summary>A service whose value-row lookup returns nothing unless a value is given.</summary>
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

    static SettingsDocument Doc(string json) => SettingsFileReader.Parse(json);

    static InventoryComponent Variable(string name, int? type = null, int? secretStore = null) =>
        new(ConfigurableComponentKind.EnvironmentVariable, name, Guid.NewGuid(), null, Type: type, SecretStore: secretStore);

    static InventoryComponent Reference(string name, string? connectionId) =>
        new(ConfigurableComponentKind.ConnectionReference, name, Guid.NewGuid(), null, CurrentValue: connectionId);

    static InventoryComponent Flow(string name, bool enabled) =>
        new(ConfigurableComponentKind.CloudFlow, name, Guid.NewGuid(), enabled);

    static InventoryComponent Step(string name, bool enabled) =>
        new(ConfigurableComponentKind.PluginStep, name, Guid.NewGuid(), enabled);

    static InventoryComponent ClassicWorkflow(string name, bool enabled) =>
        new(ConfigurableComponentKind.Workflow, name, Guid.NewGuid(), enabled);

    // The skeleton is what a real `pac solution create-settings` run emits: values empty, ConnectorId
    // present, and a third section beyond the two the published parameter docs list.
    const string PacSkeleton = """
        {
          "EnvironmentVariables": [
            {
              "SchemaName": "cr123_ApiUrl",
              "Value": ""
            }
          ],
          "ConnectionReferences": [
            {
              "LogicalName": "cr123_dataverse",
              "ConnectionId": "",
              "ConnectorId": "/providers/Microsoft.PowerApps/apis/shared_commondataserviceforapps"
            }
          ],
          "CopilotAgents": []
        }
        """;

    // ── Live capture ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Build_FillsEmptyValuesFromTheEnvironment()
    {
        var inventory = new SolutionInventory([Variable("cr123_ApiUrl"), Reference("cr123_dataverse", "conn-guid")]);

        var result = await new ConfigurePullService()
            .BuildAsync(Service("https://live.invalid"), Doc(PacSkeleton), null, inventory, CancellationToken.None);

        var written = SettingsFileReader.Write(result.Document);

        written.Should().Contain("https://live.invalid");
        written.Should().Contain("conn-guid");
    }

    // R12a: the section Microsoft added without warning survives a pull, because it is carried rather than
    // modelled. This is the whole reason the skeleton comes from pac instead of being generated here.
    [Fact]
    public async Task Build_CarriesAPacSectionFlowlineDoesNotModel()
    {
        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), null, new SolutionInventory([]), CancellationToken.None);

        result.Document.PassThrough.Should().ContainKey("CopilotAgents");
    }

    [Fact]
    public async Task Build_ConnectorIdIsUntouched()
    {
        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), null, new SolutionInventory([]), CancellationToken.None);

        SettingsFileReader.Write(result.Document)
            .Should().Contain("shared_commondataserviceforapps");
    }

    // ── Forms and views: carried, never captured (KTD29) ─────────────────────────

    // A solution holds dozens of forms and views in the state they should already be in. Sweeping in every
    // one that happens to be off would bury the handful of entries a file is actually for.
    [Fact]
    public async Task Build_AFormThatIsOff_IsNotCaptured()
    {
        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), null,
            new SolutionInventory([
                new InventoryComponent(ConfigurableComponentKind.Form, "account.Old", Guid.NewGuid(), false, Table: "account"),
                new InventoryComponent(ConfigurableComponentKind.View, "account.Archive", Guid.NewGuid(), false, Table: "account"),
            ]),
            CancellationToken.None);

        result.Document.Forms.Should().BeEmpty();
        result.Document.Views.Should().BeEmpty();
    }

    // Carried rather than skipped. A pull rebuilds the document, so a section left unwired would have the
    // next capture quietly delete every form and view someone had declared.
    [Fact]
    public async Task Build_AFormAlreadyDeclared_SurvivesTheCapture()
    {
        var existing = Doc("""
            {
              "EnvironmentVariables": [],
              "ConnectionReferences": [],
              "Forms": { "account.New": true },
              "Views": { "account.Archive": false }
            }
            """);

        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), existing,
            new SolutionInventory([
                new InventoryComponent(ConfigurableComponentKind.Form, "account.New", Guid.NewGuid(), true, Table: "account"),
                new InventoryComponent(ConfigurableComponentKind.View, "account.Archive", Guid.NewGuid(), false, Table: "account"),
            ]),
            CancellationToken.None);

        result.Document.Forms.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new { Name = "account.New", Enabled = true });
        result.Document.Views.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new { Name = "account.Archive", Enabled = false });
    }

    // ── Merge (R12b) ─────────────────────────────────────────────────────────

    // R12 asks a pull to capture live values and R12b asks it to preserve what the file already has. They
    // only conflict for an entry that has both, and the file wins: someone who pinned a value meant it, and
    // overwriting it would silently revert the decision on every pull.
    [Fact]
    public async Task Build_ValueAlreadyInTheFile_IsPreservedOverTheLiveOne()
    {
        var existing = Doc("""
            {
              "EnvironmentVariables": [ { "SchemaName": "cr123_ApiUrl", "Value": "https://pinned.invalid" } ],
              "ConnectionReferences": []
            }
            """);

        var result = await new ConfigurePullService().BuildAsync(
            Service("https://live.invalid"), Doc(PacSkeleton), existing,
            new SolutionInventory([Variable("cr123_ApiUrl")]), CancellationToken.None);

        var written = SettingsFileReader.Write(result.Document);

        written.Should().Contain("https://pinned.invalid");
        written.Should().NotContain("https://live.invalid");
    }

    // A reference is a declared value like any other. Replacing it with the live value would commit the
    // secret it exists to keep out of the file.
    [Fact]
    public async Task Build_ReferencesInTheFile_AreKeptAsWritten()
    {
        var existing = Doc("""
            {
              "EnvironmentVariables": [ { "SchemaName": "cr123_ApiUrl", "Value": "https://${API_HOST}/v2" } ],
              "ConnectionReferences": [ { "LogicalName": "cr123_dataverse", "ConnectionId": "${CONN_DV}" } ]
            }
            """);

        var result = await new ConfigurePullService().BuildAsync(
            Service("https://live.invalid"), Doc(PacSkeleton), existing,
            new SolutionInventory([Variable("cr123_ApiUrl"), Reference("cr123_dataverse", "live-conn")]),
            CancellationToken.None);

        var written = SettingsFileReader.Write(result.Document);

        written.Should().Contain("https://${API_HOST}/v2").And.Contain("${CONN_DV}");
        written.Should().NotContain("live.invalid").And.NotContain("live-conn");
    }

    // AE5a/R12b: a solution that gained a variable gets a new entry, and the values already in the file are
    // left alone.
    [Fact]
    public async Task Build_NewComponent_IsAddedAndReported()
    {
        var existing = Doc("""{ "EnvironmentVariables": [], "ConnectionReferences": [] }""");

        var result = await new ConfigurePullService().BuildAsync(
            Service("https://live.invalid"), Doc(PacSkeleton), existing,
            new SolutionInventory([Variable("cr123_ApiUrl")]), CancellationToken.None);

        result.Added.Should().Contain(a => a.Contains("cr123_ApiUrl"));
    }

    // An environment variable or connection reference that left the solution is dropped, as
    // `pac solution create-settings` would not list it, and named so the run can say so.
    [Fact]
    public async Task Build_EntryWhoseComponentIsGone_IsDroppedAndNamed()
    {
        var existing = Doc("""
            {
              "EnvironmentVariables": [ { "SchemaName": "cr123_Retired", "Value": "still-here" } ],
              "ConnectionReferences": [ { "LogicalName": "flcr_Gone", "ConnectionId": "abc" } ]
            }
            """);

        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), existing, new SolutionInventory([]), CancellationToken.None);

        result.Dropped.Should().Contain(v => v.Contains("cr123_Retired"));
        result.Dropped.Should().Contain(v => v.Contains("flcr_Gone"));
        result.Vanished.Should().BeEmpty();
        SettingsFileReader.Write(result.Document).Should().NotContain("cr123_Retired").And.NotContain("flcr_Gone");
    }

    // The state classes used to carry a vanished entry forward without saying so, which left a settings file
    // quietly naming a flow nobody could find any more.
    [Fact]
    public async Task Build_FlowEntryWhoseComponentLeftTheSolution_IsKeptAndReported()
    {
        var existing = Doc("""
            { "CloudFlows": { "Deleted flow": false } }
            """);

        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), existing, new SolutionInventory([]), CancellationToken.None);

        result.Vanished.Should().Contain(v => v.Contains("Deleted flow"));
        result.Dropped.Should().BeEmpty();
        result.Document.CloudFlows.Should().ContainSingle().Which.Name.Should().Be("Deleted flow");
    }

    // The counterpart: a flow the file declares that is simply switched on is still in the solution, and
    // reporting it as gone would send someone deleting a line they need.
    [Fact]
    public async Task Build_FlowEntryWhoseComponentIsOn_IsNotReportedAsVanished()
    {
        var existing = Doc("""
            { "CloudFlows": { "Order Processing": true } }
            """);

        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), existing,
            new SolutionInventory([Flow("Order Processing", true)]), CancellationToken.None);

        result.Vanished.Should().BeEmpty();
        result.Document.CloudFlows.Should().ContainSingle().Which.Enabled.Should().BeTrue();
    }

    // ── Determinism (R12c) ───────────────────────────────────────────────────

    [Fact]
    public async Task Build_PulledTwiceAgainstAnUnchangedEnvironment_IsByteIdentical()
    {
        var inventory = new SolutionInventory(
        [
            Variable("cr123_ApiUrl"),
            Reference("cr123_dataverse", "conn-guid"),
            Flow("nightly_sync", false),
            Step("audit_step", false),
        ]);

        var service = new ConfigurePullService();

        var first = await service.BuildAsync(
            Service("https://live.invalid"), Doc(PacSkeleton), null, inventory, CancellationToken.None);
        var firstText = SettingsFileReader.Write(first.Document);

        var second = await service.BuildAsync(
            Service("https://live.invalid"), Doc(PacSkeleton), SettingsFileReader.Parse(firstText), inventory,
            CancellationToken.None);

        SettingsFileReader.Write(second.Document).Should().Be(firstText);
    }

    [Fact]
    public async Task Build_KeepsTheExistingFilesLineEndings()
    {
        var existing = SettingsFileReader.Parse("{\r\n  \"EnvironmentVariables\": []\r\n}");

        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), existing, new SolutionInventory([]), CancellationToken.None);

        SettingsFileReader.Write(result.Document).Should().Contain("\r\n");
    }

    // ── State classes (R12) ──────────────────────────────────────────────────

    // Deploy already activates what it imports, and absence means untouched, so an entry saying a component
    // is on describes what would have happened anyway. Only the deliberate exceptions are worth a line.
    [Fact]
    public async Task Build_WritesOnlyTheComponentsThatAreOff()
    {
        var inventory = new SolutionInventory(
        [
            Flow("nightly_sync", false),
            Flow("order_processing", true),
            Step("audit_step", false),
            Step("validation_step", true),
        ]);

        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), null, inventory, CancellationToken.None);

        result.Document.CloudFlows.Should().ContainSingle().Which.Name.Should().Be("nightly_sync");
        result.Document.PluginSteps.Should().ContainSingle().Which.Name.Should().Be("audit_step");
    }

    // Someone who wrote "Enabled": true wrote it on purpose — a pull that dropped every on-state entry would
    // erase the record of a deliberate re-enable.
    [Fact]
    public async Task Build_AnOnComponentTheFileAlreadyDeclares_KeepsItsLine()
    {
        var existing = Doc("""
            { "EnvironmentVariables": [], "CloudFlows": { "order_processing": true } }
            """);

        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), existing,
            new SolutionInventory([Flow("order_processing", true)]), CancellationToken.None);

        result.Document.CloudFlows.Should().ContainSingle()
            .Which.Should().Be(new ComponentStateEntry("order_processing", true));
    }

    // A variable with no current value runs on its default. Capture says so with null, which apply leaves
    // alone, so a fresh capture applies cleanly. Without a default there is nothing to run on: that is a gap,
    // and "" keeps it one, so apply stops on it until someone fills it in.
    [Theory]
    [InlineData("https://default.invalid", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public async Task Build_AnUnsetVariable_IsNullWhenItHasADefault_AndEmptyWhenNot(string? defaultValue, bool expectNull)
    {
        var entryJson = defaultValue is null
            ? """{ "SchemaName": "cr123_ApiUrl", "Value": "" }"""
            : $$"""{ "SchemaName": "cr123_ApiUrl", "DefaultValue": "{{defaultValue}}", "Value": "" }""";
        var skeleton = Doc($$"""{ "EnvironmentVariables": [ {{entryJson}} ] }""");

        var result = await new ConfigurePullService().BuildAsync(
            Service(), skeleton, null, new SolutionInventory([Variable("cr123_ApiUrl")]), CancellationToken.None);

        var value = SettingsSectionEntries.In(result.Document, SettingsSectionEntries.EnvironmentVariables).Single()["Value"];
        if (expectNull) value.Should().BeNull();
        else value!.GetValue<string>().Should().BeEmpty();
    }

    // pac's template carries more than the value. A capture fills the value and leaves the rest as pac wrote it.
    [Fact]
    public async Task Build_KeepsThePacTemplateFieldsAroundTheValue()
    {
        var skeleton = Doc("""
            {
              "EnvironmentVariables": [
                {
                  "SchemaName": "cr123_ApiUrl",
                  "Name": "Api url",
                  "TypeId": 100000000,
                  "DefaultValue": "https://default.invalid",
                  "Description": "Where the API lives",
                  "IsRequired": true,
                  "Value": ""
                }
              ]
            }
            """);

        var result = await new ConfigurePullService().BuildAsync(
            Service("https://live.invalid"), skeleton, null,
            new SolutionInventory([Variable("cr123_ApiUrl")]), CancellationToken.None);

        var entry = SettingsSectionEntries.In(result.Document, SettingsSectionEntries.EnvironmentVariables).Single();
        entry["DefaultValue"]!.GetValue<string>().Should().Be("https://default.invalid");
        entry["TypeId"]!.GetValue<int>().Should().Be(100000000);
        entry["IsRequired"]!.GetValue<bool>().Should().BeTrue();
        entry["Name"]!.GetValue<string>().Should().Be("Api url");
        entry["Description"]!.GetValue<string>().Should().Be("Where the API lives");
        entry["Value"]!.GetValue<string>().Should().Be("https://live.invalid");
    }

    // Only an empty string or a missing entry is blank. A single space is a value, and null is a declared clear.
    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task Build_AWhitespaceOrNullValueInTheExistingFile_IsKeptOverTheLiveValue(string? declared)
    {
        var json = declared is null ? "null" : $"\"{declared}\"";
        var existing = Doc($$"""{ "EnvironmentVariables": [ { "SchemaName": "cr123_ApiUrl", "Value": {{json}} } ] }""");

        var result = await new ConfigurePullService().BuildAsync(
            Service("https://live.invalid"), Doc(PacSkeleton), existing,
            new SolutionInventory([Variable("cr123_ApiUrl")]), CancellationToken.None);

        var entry = SettingsSectionEntries.In(result.Document, SettingsSectionEntries.EnvironmentVariables).Single();
        SettingsSectionEntries.ReadValue(entry, "Value").Should().Be(
            declared is null ? (DeclaredValueKind.Null, null) : (DeclaredValueKind.Text, declared));
    }

    // ── Secrets (R13) ────────────────────────────────────────────────────────

    // A Key Vault-backed Secret stores a reference — subscription, vault, secret name — not the secret. Those
    // fields are what makes the variable reproducible, and they are not sensitive.
    [Fact]
    public async Task Build_KeyVaultBackedSecret_IsPulledVerbatim()
    {
        var inventory = new SolutionInventory(
            [Variable("cr123_ApiKey", ConfigurePullService.SecretType, ConfigurePullService.KeyVaultSecretStore)]);

        var skeleton = Doc("""{ "EnvironmentVariables": [ { "SchemaName": "cr123_ApiKey", "Value": "" } ] }""");

        var result = await new ConfigurePullService()
            .BuildAsync(Service("{\"vault\":\"contoso-kv\"}"), skeleton, null, inventory, CancellationToken.None);

        SettingsFileReader.Write(result.Document).Should().Contain("contoso-kv");
        result.Placeholders.Should().BeEmpty();
    }

    // Every other store holds the secret itself. R13 fails closed, so the value row is never even queried.
    [Theory]
    [InlineData(1)]      // Microsoft Dataverse
    [InlineData(99)]     // a store this build has never heard of
    [InlineData(null)]   // no store recorded at all
    public async Task Build_SecretNotBackedByKeyVault_WritesAnEmptyValueAndReadsNothing(int? secretStore)
    {
        var service = Service("super-secret");
        var inventory = new SolutionInventory(
            [Variable("cr123_ApiKey", ConfigurePullService.SecretType, secretStore)]);

        var skeleton = Doc("""{ "EnvironmentVariables": [ { "SchemaName": "cr123_ApiKey", "Value": "" } ] }""");

        var result = await new ConfigurePullService()
            .BuildAsync(service, skeleton, null, inventory, CancellationToken.None);

        var written = SettingsFileReader.Write(result.Document);

        // As pac's create-settings writes a secret: an empty Value, not a stand-in text.
        var entry = SettingsSectionEntries.In(result.Document, SettingsSectionEntries.EnvironmentVariables).Single();
        SettingsSectionEntries.ReadValue(entry, "Value").Should().Be((DeclaredValueKind.Text, ""));
        written.Should().NotContain("super-secret");
        result.Placeholders.Should().ContainSingle().Which.Should().Be("cr123_ApiKey");
        await service.DidNotReceive().RetrieveMultipleAsync(Arg.Any<QueryExpression>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void IsUnreadableSecret_OrdinaryVariable_IsReadable()
    {
        ConfigurePullService.IsUnreadableSecret(Variable("cr123_ApiUrl")).Should().BeFalse();
    }

    // A value typed in by hand against a variable Flowline will not manage. No care with the file would
    // catch this one, so the definition's own type and store are checked too.
    [Fact]
    public async Task Apply_HandWrittenValueForAnUnreadableSecret_IsSkipped()
    {
        var inventory = new SolutionInventory(
            [Variable("cr123_ApiKey", ConfigurePullService.SecretType, secretStore: 1)]);

        var document = Doc("""
            { "EnvironmentVariables": [ { "SchemaName": "cr123_ApiKey", "Value": "typed-in-by-hand" } ] }
            """);

        var service = Service("real-secret");
        var outcome = await new ConfigureApplyService()
            .ApplyAsync(service, document, inventory, RunMode.Normal, CancellationToken.None);

        outcome.Skipped.Should().Be(1);
        await service.DidNotReceive().UpdateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
        await service.DidNotReceive().CreateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
    }

    // A Key Vault-backed secret is a reference, not a secret, so it stays writable.
    [Fact]
    public async Task Apply_KeyVaultBackedSecret_IsStillWritten()
    {
        var inventory = new SolutionInventory(
            [Variable("cr123_ApiKey", ConfigurePullService.SecretType, ConfigurePullService.KeyVaultSecretStore)]);

        var document = Doc("""
            { "EnvironmentVariables": [ { "SchemaName": "cr123_ApiKey", "Value": "{\"vault\":\"contoso-kv\"}" } ] }
            """);

        var outcome = await new ConfigureApplyService()
            .ApplyAsync(Service(), document, inventory, RunMode.Normal, CancellationToken.None);

        outcome.Applied.Should().Be(1);
    }

    // ── AE1: pulled, then applied back, changes nothing ──────────────────────

    // The discriminating round trip. A variable with no live value pulls as an empty string, which apply now
    // refuses until someone fills it in or deletes the entry, so the variable's entry is deleted here and the
    // rest of the file has to apply back as no change.
    [Fact]
    public async Task Build_ThenApply_AgainstTheSameEnvironment_WritesNothing()
    {
        var inventory = new SolutionInventory(
        [
            Variable("cr123_ApiUrl"),
            Reference("cr123_dataverse", "conn-guid"),
            Flow("nightly_sync", false),
        ]);

        var pullService = Service();  // no value row: the variable has no live value
        var pulled = await new ConfigurePullService()
            .BuildAsync(pullService, Doc(PacSkeleton), null, inventory, CancellationToken.None);

        var applyService = Service();
        pulled.Document.PassThrough.Remove("EnvironmentVariables");
        var outcome = await new ConfigureApplyService().ApplyAsync(
            applyService, SettingsFileReader.Parse(SettingsFileReader.Write(pulled.Document)),
            inventory, RunMode.Normal, CancellationToken.None);

        outcome.Failed.Should().Be(0);
        outcome.Skipped.Should().Be(0);
        outcome.Applied.Should().Be(0, "a file applied to the environment it came from changes nothing");
        await applyService.DidNotReceive().CreateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
        await applyService.DidNotReceive().UpdateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
    }

    // The specific way AE1 failed first: the apply path had no way to see a connection reference's current
    // binding, so it rewrote every one of them on every run — a write against a live environment for a file
    // that declared exactly what was already there.
    [Fact]
    public async Task Build_ThenApply_ConnectionReferenceAlreadyBound_IsUnchanged()
    {
        var inventory = new SolutionInventory([Reference("cr123_dataverse", "conn-guid")]);

        var pulled = await new ConfigurePullService()
            .BuildAsync(Service(), Doc(PacSkeleton), null, inventory, CancellationToken.None);

        var applyService = Service();
        pulled.Document.PassThrough.Remove("EnvironmentVariables");
        var outcome = await new ConfigureApplyService().ApplyAsync(
            applyService, pulled.Document, inventory, RunMode.Normal, CancellationToken.None);

        outcome.Unchanged.Should().Be(1);
        outcome.Applied.Should().Be(0);
        await applyService.DidNotReceive().UpdateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>());
    }

    // Dataverse keeps cloud flows and classic workflows in one table, so an inventory that did not separate
    // them wrote both into one section. Whoever edits the file cares about the difference.
    [Fact]
    public async Task Build_ClassicWorkflowsAndCloudFlows_LandInSeparateSections()
    {
        var inventory = new SolutionInventory(
        [
            Flow("Order Processing", false),
            ClassicWorkflow("Escalate case", false),
        ]);

        var result = await new ConfigurePullService().BuildAsync(
            Service(), Doc(PacSkeleton), null, inventory, CancellationToken.None);

        result.Document.CloudFlows.Should().ContainSingle().Which.Name.Should().Be("Order Processing");
        result.Document.Workflows.Should().ContainSingle().Which.Name.Should().Be("Escalate case");
    }

    // ── ProcessOwner ─────────────────────────────────────────────────────────

    // Capture never chooses an owner: it would pin whoever happened to import last. One the team already
    // declared survives, because the document is rebuilt from PAC's skeleton, which knows nothing of it.
    [Fact]
    public async Task Build_KeepsTheExistingProcessOwner()
    {
        var existing = Doc("""{ "EnvironmentVariables": [], "ProcessOwner": "svc-flows@contoso.com" }""");

        var result = await new ConfigurePullService()
            .BuildAsync(Service(), Doc(PacSkeleton), existing, new SolutionInventory([]), CancellationToken.None);

        result.Document.ProcessOwner.Should().Be(existing.ProcessOwner);
    }

    [Fact]
    public async Task Build_NoExistingProcessOwner_WritesNone()
    {
        var result = await new ConfigurePullService()
            .BuildAsync(Service(), Doc(PacSkeleton), Doc(PacSkeleton), new SolutionInventory([Flow("MyFlow", true)]), CancellationToken.None);

        result.Document.ProcessOwner.Should().BeNull();
    }
}
