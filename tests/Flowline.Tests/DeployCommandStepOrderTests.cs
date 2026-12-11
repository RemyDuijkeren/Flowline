using FluentAssertions;
using Flowline.Commands;
using static Flowline.Commands.DeployCommand.DeployStep;

namespace Flowline.Tests;

// Pins which checks run before import, and in what order, per route. The command walks this list, so an
// expected sequence that changes here is a visible change to what a deploy prints and which failure wins.
public class DeployCommandStepOrderTests
{
    static IReadOnlyList<DeployCommand.DeployStep> Steps(DeployCommand.DeployRoute route, bool binariesFromBuild = false, bool dryRun = false) =>
        DeployCommand.PlanSteps(route, binariesFromBuild, dryRun);

    [Fact]
    public void FromSource_PacksAfterTheEnvironmentChecks_VersionFromLocalSolutionXml() =>
        Steps(DeployCommand.DeployRoute.FromSource).Should().Equal(
            ResolveTarget, GitClean, TargetCheck, ReadLocalVersion, DtapGate, FirstImport, Drift, Connect, HoldingCheck, Pack, CiHandoff);

    [Fact]
    public void FromSource_BinariesFromBuild_BuildsAfterGitClean_SkipsDrift() =>
        Steps(DeployCommand.DeployRoute.FromSource, binariesFromBuild: true).Should().Equal(
            ResolveTarget, GitClean, Build, TargetCheck, ReadLocalVersion, DtapGate, FirstImport, Connect, HoldingCheck, Pack, CiHandoff);

    [Fact]
    public void ZipInProject_ReadsManifestAfterTargetCheck_ChecksNameAndManaged_NoGitCleanDriftOrPack() =>
        Steps(DeployCommand.DeployRoute.ZipInProject).Should().Equal(
            ResolveTarget, TargetCheck, ReadManifest, CheckNameAndManaged, DtapGate, FirstImport, Connect, HoldingCheck, CiHandoff);

    [Fact]
    public void Standalone_ReadsManifestAndPrintsIdentityBeforeTargetCheck_NoNameOrManagedCheck() =>
        Steps(DeployCommand.DeployRoute.Standalone).Should().Equal(
            ResolveTarget, ReadManifest, IdentityNote, TargetCheck, DtapGate, FirstImport, Connect, HoldingCheck, CiHandoff);

    [Theory]
    [InlineData(DeployCommand.DeployRoute.FromSource, false)]
    [InlineData(DeployCommand.DeployRoute.FromSource, true)]
    [InlineData(DeployCommand.DeployRoute.ZipInProject, false)]
    [InlineData(DeployCommand.DeployRoute.Standalone, false)]
    public void DryRun_DropsOnlyTheCiHandoff(DeployCommand.DeployRoute route, bool binariesFromBuild)
    {
        var real = Steps(route, binariesFromBuild);
        var dry = Steps(route, binariesFromBuild, dryRun: true);

        real.Should().EndWith(CiHandoff);
        dry.Should().Equal(real.Take(real.Count - 1));
    }

    [Theory]
    [InlineData(false, false, DeployCommand.DeployRoute.FromSource)]
    [InlineData(true, false, DeployCommand.DeployRoute.ZipInProject)]
    [InlineData(true, true, DeployCommand.DeployRoute.Standalone)]
    public void ResolveRoute_FromPathAndProject(bool usingExplicitArtifact, bool standalone, DeployCommand.DeployRoute expected) =>
        DeployCommand.ResolveRoute(usingExplicitArtifact, standalone).Should().Be(expected);
}
