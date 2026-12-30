using FluentAssertions;
using Flowline.Commands;
using Flowline.Core;
using Flowline.Core.Configure;
using Flowline.Core.Deploy;
using Flowline.Core.Environments;
using Flowline.Core.Models;
using Flowline.Diagnostics;
using Flowline.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using NSubstitute;
using Spectre.Console;
using Spectre.Console.Testing;

namespace Flowline.Tests.Services;

public class SettingsApplyServiceTests
{
    readonly TestConsole _console = new();
    readonly IOrganizationServiceAsync2 _service = Substitute.For<IOrganizationServiceAsync2>();

    public SettingsApplyServiceTests() =>
        _service.RetrieveMultipleAsync(Arg.Any<Microsoft.Xrm.Sdk.Query.QueryExpression>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new EntityCollection()));

    static InventoryComponent Flow(string name, bool enabled) =>
        new(ConfigurableComponentKind.CloudFlow, name, Guid.NewGuid(), enabled);

    static InventoryComponent Variable(string name) =>
        new(ConfigurableComponentKind.EnvironmentVariable, name, Guid.NewGuid(), null);

    static InventoryComponent Reference(string name) =>
        new(ConfigurableComponentKind.ConnectionReference, name, Guid.NewGuid(), null);

    SettingsApplyService ServiceReading(params InventoryComponent[] inventory) =>
        new(_console, (_, _, _) => Task.FromResult(new SolutionInventory(inventory)));

    PostDeployContext Context(string? settingsJson, RunMode mode = RunMode.Normal) =>
        new(_service, new DeploySolutionInfo("Sol", "https://target", false, true), mode, "p.zip", "src",
            Settings: settingsJson is null ? null : SettingsFileReader.Parse(settingsJson),
            SettingsFileName: "settings.json", EnvironmentDisplayName: "PROD");

    [Fact]
    public async Task WithoutADocument_BothHooksAreInert()
    {
        var reads = 0;
        var sut = new SettingsApplyService(_console, (_, _, _) => { reads++; return Task.FromResult(new SolutionInventory([])); });

        await sut.RunPreImportAsync(Context(null, RunMode.DryRun), CancellationToken.None);
        var outcome = await sut.RunPostImportAsync(Context(null), CancellationToken.None);

        outcome.Should().Be(PostDeployOutcome.Clean);
        _console.Output.Should().BeEmpty();
        reads.Should().Be(0);
    }

    [Fact]
    public async Task WriteFailure_BecomesAFinding_AndDeployResolvesToPartialSuccess()
    {
        _service.When(s => s.UpdateAsync(Arg.Any<Entity>(), Arg.Any<CancellationToken>()))
            .Do(_ => throw new System.ServiceModel.FaultException<OrganizationServiceFault>(
                new OrganizationServiceFault { ErrorCode = 1 }, "no"));

        var outcome = await ServiceReading(Reference("cr_a")).RunPostImportAsync(
            Context("""{ "ConnectionReferences": [ { "LogicalName": "cr_a", "ConnectionId": "abc" } ] }"""),
            CancellationToken.None);

        outcome.Findings.Should().Be(1);
        DeployCommand.ResolvePostImportExitCode([outcome]).Should().Be(ExitCode.PartialSuccess);
        _console.Output.Should().Contain("cr_a");
    }

    [Fact]
    public async Task EveryDeclaredComponentSkipped_IsInconclusive_AndDeployResolvesTo19()
    {
        var outcome = await ServiceReading().RunPostImportAsync(
            Context("""{ "CloudFlows": { "gone_flow": true } }"""), CancellationToken.None);

        outcome.Should().Be(new PostDeployOutcome(0, true, null));
        DeployCommand.ResolvePostImportExitCode([outcome]).Should().Be(ExitCode.Inconclusive);
        _console.Output.Should().Contain("gone_flow");
    }

    [Fact]
    public async Task ApplyThrowing_DoesNotEscapeTheHook_AndCountsAsAFinding()
    {
        // The file names a variable the target lacks, which makes apply throw before its first write.
        var outcome = await ServiceReading().RunPostImportAsync(
            Context("""{ "EnvironmentVariables": [ { "SchemaName": "a_v", "Value": "x" } ] }"""), CancellationToken.None);

        outcome.Findings.Should().Be(1);
        DeployCommand.ResolvePostImportExitCode([outcome]).Should().Be(ExitCode.PartialSuccess);
        _console.Output.Should().Contain("a_v")
            .And.Contain("flowline settings apply https://target --settings-file settings.json");
    }

    [Fact]
    public async Task CleanApply_ReturnsClean_AndDoesNotPrintAFinishLine()
    {
        var outcome = await ServiceReading(Flow("f", enabled: false)).RunPostImportAsync(
            Context("""{ "CloudFlows": { "f": true } }"""), CancellationToken.None);

        outcome.Should().Be(PostDeployOutcome.Clean);
        _console.Output.Should().Contain("1 applied").And.NotContain("is configured");
    }

    // What the run leaves off without anyone having said so is named, whatever its class, so someone can
    // decide. Declared either way or already on, it needs no line.
    [Fact]
    public async Task ComponentsOffAndNotInTheFile_AreNamedWithTheirTypeAndTheCommandToTurnThemOn()
    {
        _console.Profile.Width = 200;
        var context = Context("""{ "CloudFlows": { "declared_off": false, "declared_on": true } }""") with { Role = EnvironmentRole.Prod };

        await ServiceReading(
            Flow("declared_off", false), Flow("declared_on", true), Flow("running", true),
            Flow("[Order] forgotten", false),
            new InventoryComponent(ConfigurableComponentKind.CloudFlow, "stopped", Guid.NewGuid(), false, Suspended: true),
            new InventoryComponent(ConfigurableComponentKind.PluginStep, "a_step", Guid.NewGuid(), false))
            .RunPostImportAsync(context, CancellationToken.None);

        _console.Output.Should().Contain("3 components are off in PROD, and the settings file doesn't mention them:")
            .And.MatchRegex(@"off\s+flow\s+\[Order\] forgotten")
            .And.MatchRegex(@"suspended\s+flow\s+stopped")
            .And.MatchRegex(@"off\s+plugin\s+a_step")
            .And.Contain("flowline settings toggle prod \"<name>\" --on")
            .And.NotMatchRegex(@"off\s+flow\s+declared_off").And.NotContain("running")
            // A capture would record an accident as intended, so it isn't suggested for these.
            .And.NotContain("settings capture");
    }

    [Fact]
    public async Task AUrlTarget_GetsAToggleCommandWithTheUrl()
    {
        _console.Profile.Width = 200;

        await ServiceReading(Flow("f", false)).RunPostImportAsync(Context("{}"), CancellationToken.None);

        _console.Output.Should().Contain("1 component is off in PROD")
            .And.Contain("flowline settings toggle https://target \"<name>\" --on");
    }

    [Fact]
    public async Task AVariableNotInTheFile_StillPointsAtCapture_AndIsNotListedAsOff()
    {
        _console.Profile.Width = 200;

        await ServiceReading(Variable("cr_url")).RunPostImportAsync(Context("{}"), CancellationToken.None);

        _console.Output.Should().Contain("settings capture").And.NotContain("off in PROD");
    }

    // An interrupted run counts what it never reached as undeclared, although the file may well name it.
    [Fact]
    public void AnInterruptedRun_ListsNothingAsMissingFromTheFile()
    {
        SettingsSupport.Report(_console, new ApplyOutcome([], [Flow("not_reached", false)], Cancelled: true),
            RunMode.Normal, "PROD", "prod");

        _console.Output.Should().NotContain("not_reached").And.NotContain("mention");
    }

    [Fact]
    public async Task DryRunPreview_WritesNothing_AndNamesAComponentThePackageAddsAsNotYetThere()
    {
        var sut = ServiceReading(Variable("a_existing"));

        await sut.RunPreImportAsync(
            Context("""
                { "EnvironmentVariables": [
                    { "SchemaName": "a_existing", "Value": "x" },
                    { "SchemaName": "a_new", "Value": "y" } ] }
                """, RunMode.DryRun),
            CancellationToken.None);

        _console.Output.Should().Contain("a_new").And.Contain("isn't in the environment yet");
        _console.Output.Should().Contain("a_existing");
        _service.ReceivedCalls().Select(c => c.GetMethodInfo().Name)
            .Should().NotContain(n => n.StartsWith("Update") || n.StartsWith("Create") || n.StartsWith("Delete"));
    }

    [Fact]
    public async Task NormalRun_PreImportDoesNothing()
    {
        var reads = 0;
        var sut = new SettingsApplyService(_console, (_, _, _) => { reads++; return Task.FromResult(new SolutionInventory([])); });

        await sut.RunPreImportAsync(Context("""{ "CloudFlows": { "f": true } }"""), CancellationToken.None);

        reads.Should().Be(0);
        _console.Output.Should().BeEmpty();
    }

    [Fact]
    public async Task TimeoutAfterTheImport_DoesNotEscapeTheHook()
    {
        // An HTTP timeout surfaces as a cancellation while the run's own token is not cancelled.
        var sut = new SettingsApplyService(_console, (_, _, _) => throw new TaskCanceledException("timed out"));

        var outcome = await sut.RunPostImportAsync(
            Context("""{ "CloudFlows": { "f": true } }"""), CancellationToken.None);

        DeployCommand.ResolvePostImportExitCode([outcome]).Should().Be(ExitCode.PartialSuccess);
    }

    [Fact]
    public async Task DryRunPreview_ReadFailure_DoesNotEscape()
    {
        var sut = new SettingsApplyService(_console, (_, _, _) => throw new InvalidOperationException("boom"));

        var act = () => sut.RunPreImportAsync(
            Context("""{ "CloudFlows": { "f": true } }""", RunMode.DryRun), CancellationToken.None);

        await act.Should().NotThrowAsync();
        _console.Output.Should().Contain("boom");
    }

    [Fact]
    public void Registration_PutsTheApplyAfterOrphanCleanup_AndBeforeThePackageAssemblyServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<IAnsiConsole>());
        services.AddSingleton<SubprocessCapture>();
        PostDeployServiceRegistration.RegisterPostDeployServices(services);

        var active = DeployCommand.ResolveActiveServices(
            services.BuildServiceProvider().GetServices<IPostDeployService>(),
            new DeployCommand.Settings { SkipComponentCheck = true, SkipSolutionCheck = true, NoBackup = true });

        var types = active.Select(s => s.GetType().Name).ToList();
        types.Should().ContainInOrder(
            "OrphanCleanupService", "SettingsApplyService",
            "PluginPackageAssemblyRepairService", "PluginPackageAssemblyCheckService");
        types.Last().Should().Be("PluginPackageAssemblyCheckService");
    }
}
