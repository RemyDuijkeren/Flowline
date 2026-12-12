using FluentAssertions;
using Flowline.Commands;
using Flowline.Core.Config;
using Flowline.Services;
using Flowline.Settings;

namespace Flowline.Tests;

public class PackCommandTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), $"PackCommand_{Guid.NewGuid():N}");

    public PackCommandTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Settings_ExposePreflightCacheAndForce()
    {
        typeof(PackCommand.Settings).GetProperty(nameof(DataverseSettings.NoCache)).Should().NotBeNull();
        typeof(PackCommand.Settings).GetProperty(nameof(DataverseSettings.Force)).Should().NotBeNull();
    }

    [Fact]
    public void ValidSpecifiers_AreDriftDirtyAndAllOnly()
    {
        PackCommand.ValidSpecifiers.Should().BeEquivalentTo("drift", "dirty", "all");
    }

    // --unmanaged is this run only: the saved setting must not change.
    [Fact]
    public void PackSolution_Unmanaged_OnManagedProject_PacksUnmanaged_WithoutTouchingConfig()
    {
        var configured = new ProjectSolution { UniqueName = "Contoso", IncludeManaged = true, PluginPackageMode = PluginPackageMode.Dll };

        var packed = PackCommand.PackSolution(configured, unmanaged: true);

        packed.IncludeManaged.Should().BeFalse();
        packed.UniqueName.Should().Be("Contoso");
        packed.PluginPackageMode.Should().Be(PluginPackageMode.Dll);
        configured.IncludeManaged.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void PackSolution_PacksAsConfigured_OtherwiseOrForUnmanagedProject(bool includeManaged, bool unmanaged)
    {
        var configured = new ProjectSolution { UniqueName = "Contoso", IncludeManaged = includeManaged };

        PackCommand.PackSolution(configured, unmanaged).IncludeManaged.Should().Be(includeManaged && !unmanaged);
    }

    [Theory]
    [InlineData("Mapping.xml")]
    [InlineData("mapping.xml")]
    [InlineData("solution-mapping.xml")]
    public void FindMappingFile_FindsMappingFileBesideTheCdsproj(string fileName)
    {
        File.WriteAllText(Path.Combine(_folder, fileName), "<Mapping />");

        SolutionPackService.FindMappingFile(_folder).Should().Be(fileName);
    }

    [Fact]
    public void FindMappingFile_ReturnsNull_WhenNoMappingFile()
    {
        File.WriteAllText(Path.Combine(_folder, "Contoso.cdsproj"), "<Project />");

        SolutionPackService.FindMappingFile(_folder).Should().BeNull();
    }

    [Theory]
    [InlineData("pack")]
    [InlineData("deploy")]
    public void BuildMappingFileNote_NamesTheCommandThatPacks(string command) =>
        SolutionPackService.BuildMappingFileNote("Mapping.xml", command)
            .Should().Be($"Found Mapping.xml — Flowline doesn't read mapping files. {command} uses what's committed; --binaries-from-build packs fresh plugin and web resource builds instead.");

    [Fact]
    public void BuildCheckerUnavailableMessage_PointsAtSkipFlag()
    {
        PackCommand.BuildCheckerUnavailableMessage("Solution check failed to run — check your PAC login and network connection.")
            .Should().Be("Solution check failed to run — check your PAC login and network connection, or pass --skip-solution-check to pack without it.");
    }
}
