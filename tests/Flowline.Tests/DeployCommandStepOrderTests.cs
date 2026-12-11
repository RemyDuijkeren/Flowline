using FluentAssertions;
using Flowline.Commands;
using static Flowline.Commands.DeployCommand.DeployStep;

namespace Flowline.Tests;

// Pins which checks run before import, and in what order, per route. The command walks this list, so an
// expected sequence that changes here is a visible change to what a deploy prints and which failure wins.
public class DeployCommandStepOrderTests
{
    static IReadOnlyList<DeployCommand.DeployStep> Steps(DeployCommand.DeployRoute route, bool dryRun = false) =>
        DeployCommand.PlanSteps(route, dryRun);

    // The target is resolved offline first, so a bad target fails before anything is packed, even on a dirty tree.
    // Then the zip is packed before any environment is contacted, and the gate reads the zip's own version.
    [Fact]
    public void FromSource_PacksFirst_ThenTheSharedChecks() =>
        Steps(DeployCommand.DeployRoute.FromSource).Should().Equal(
            ResolveTarget, ProduceZip, RouteLine, ReadManifest, TargetCheck, DtapGate, FirstImport, Connect, HoldingCheck, CiHandoff);

    [Fact]
    public void ZipInProject_ChecksNameAndManagedBeforeTheEnvironment() =>
        Steps(DeployCommand.DeployRoute.ZipInProject).Should().Equal(
            ResolveTarget, RouteLine, ReadManifest, CheckNameAndManaged, TargetCheck, DtapGate, FirstImport, Connect, HoldingCheck, CiHandoff);

    [Fact]
    public void Standalone_NoNameOrManagedCheck() =>
        Steps(DeployCommand.DeployRoute.Standalone).Should().Equal(
            ResolveTarget, RouteLine, ReadManifest, TargetCheck, DtapGate, FirstImport, Connect, HoldingCheck, CiHandoff);

    [Theory]
    [InlineData(DeployCommand.DeployRoute.FromSource)]
    [InlineData(DeployCommand.DeployRoute.ZipInProject)]
    [InlineData(DeployCommand.DeployRoute.Standalone)]
    public void DryRun_DropsOnlyTheCiHandoff(DeployCommand.DeployRoute route)
    {
        var real = Steps(route);
        var dry = Steps(route, dryRun: true);

        real.Should().EndWith(CiHandoff);
        dry.Should().Equal(real.Take(real.Count - 1));
    }

    [Fact]
    public void RouteLine_FromSource_NamesZipAndShortCommit() =>
        DeployCommand.BuildRouteLine(DeployCommand.DeployRoute.FromSource, "Contoso_1_2_0_0_unmanaged.zip", "0123456789abcdef")
            .Should().Be("Deploying Contoso_1_2_0_0_unmanaged.zip, packed from commit 0123456.");

    [Fact]
    public void RouteLine_FromSource_NoCommit_StillSaysItWasPackedHere() =>
        DeployCommand.BuildRouteLine(DeployCommand.DeployRoute.FromSource, "Contoso_1_2_0_0_unmanaged.zip", null)
            .Should().Be("Deploying Contoso_1_2_0_0_unmanaged.zip, packed from this checkout.");

    [Fact]
    public void RouteLine_ZipInProject_NamesThePathFlag() =>
        DeployCommand.BuildRouteLine(DeployCommand.DeployRoute.ZipInProject, "build.zip", null)
            .Should().Be("Deploying build.zip from --path.");

    [Fact]
    public void RouteLine_Standalone_SaysWhereIdentityComesFrom() =>
        DeployCommand.BuildRouteLine(DeployCommand.DeployRoute.Standalone, "build.zip", null)
            .Should().Be("Deploying build.zip standalone: no project here, so its identity comes from the zip.");

    [Theory]
    [InlineData(false, false, DeployCommand.DeployRoute.FromSource)]
    [InlineData(true, false, DeployCommand.DeployRoute.ZipInProject)]
    [InlineData(true, true, DeployCommand.DeployRoute.Standalone)]
    public void ResolveRoute_FromPathAndProject(bool usingExplicitArtifact, bool standalone, DeployCommand.DeployRoute expected) =>
        DeployCommand.ResolveRoute(usingExplicitArtifact, standalone).Should().Be(expected);
}
