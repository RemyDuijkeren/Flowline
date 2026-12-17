using FluentAssertions;
using Flowline.Commands;
using Flowline.Core;
using Flowline.Core.Configure;
using static Flowline.Commands.DeployCommand.DeployStep;

namespace Flowline.Tests;

public class DeployCommandSettingsFileTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("flowline-test-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    static readonly Action<string, Exception> NoCleanupFailure = (_, ex) => throw ex;

    string Write(string json)
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, json);
        return path;
    }

    static string? NoEnv(string _) => null;

    [Fact]
    public void ImportArguments_WithoutTheFlag_AreUnchanged() =>
        DeployCommand.BuildImportArguments(["x"], "a.zip", "https://t", stageAndUpgrade: false, publishChanges: false, settingsFile: null)
            .Should().Be("x solution import --path a.zip --environment https://t --async --activate-plugins");

    [Fact]
    public void ImportArguments_WithTheFlag_AddsThePath() =>
        DeployCommand.BuildImportArguments(null, "a.zip", "https://t", stageAndUpgrade: false, publishChanges: false, settingsFile: "/tmp/s.json")
            .Should().Be("solution import --path a.zip --environment https://t --async --activate-plugins --settings-file /tmp/s.json");

    [Fact]
    public void ImportArguments_WithStageAndUpgradeAndPublish_KeepsBothAndTheFlag() =>
        DeployCommand.BuildImportArguments(null, "a.zip", "https://t", stageAndUpgrade: true, publishChanges: true, settingsFile: "s.json")
            .Should().Be("solution import --path a.zip --environment https://t --async --activate-plugins --stage-and-upgrade --publish-changes --settings-file s.json");

    [Fact]
    public void PlanSteps_WithSettingsFile_ReadsItAfterTheTargetAndBeforePacking() =>
        DeployCommand.PlanSteps(DeployCommand.DeployRoute.FromSource, dryRun: false, hasSettingsFile: true)
            .Should().Equal(ResolveTarget, ReadSettingsFile, ProduceZip, RouteLine, ReadManifest, TargetCheck, DtapGate, FirstImport, Connect, HoldingCheck, CiHandoff);

    [Fact]
    public void ReadSettingsFile_EmptyValue_FailsWithConfigInvalid()
    {
        var path = Write("""{ "EnvironmentVariables": [ { "SchemaName": "a_v", "Value": "" } ] }""");

        var act = () => DeployCommand.ReadSettingsFile(path, "settings.json", NoEnv, null);

        var ex = act.Should().Throw<FlowlineException>().Which;
        ex.ExitCode.Should().Be(ExitCode.ConfigInvalid);
        ex.Message.Should().Contain("a_v").And.Contain("settings.json");
    }

    [Fact]
    public void ReadSettingsFile_UnsetReference_FailsWithValidationFailed()
    {
        var path = Write("""{ "EnvironmentVariables": [ { "SchemaName": "a_v", "Value": "${API_KEY}" } ] }""");

        var act = () => DeployCommand.ReadSettingsFile(path, "settings.json", NoEnv, null);

        act.Should().Throw<FlowlineException>().Which.ExitCode.Should().Be(ExitCode.ValidationFailed);
    }

    [Fact]
    public void ReadSettingsFile_MissingFile_FailsWithNotFound()
    {
        var act = () => DeployCommand.ReadSettingsFile(Path.Combine(_dir, "nope.json"), "nope.json", NoEnv, null);

        act.Should().Throw<FlowlineException>().Which.ExitCode.Should().Be(ExitCode.NotFound);
    }

    [Fact]
    public void ReadSettingsFile_ResolvesReferences()
    {
        var path = Write("""{ "EnvironmentVariables": [ { "SchemaName": "a_v", "Value": "${API_KEY}" } ] }""");

        var doc = DeployCommand.ReadSettingsFile(path, "settings.json", n => n == "API_KEY" ? "secret" : null, null);

        SettingsFileDeclaration.DeclaredValue(doc, ConfigurableComponentKind.EnvironmentVariable, "a_v").Should().Be("secret");
    }

    static SettingsDocument Resolved() => SettingsFileReader.Parse("""
        { "EnvironmentVariables": [ { "SchemaName": "a_v", "Value": "secret" }, { "SchemaName": "a_clear", "Value": null } ] }
        """);

    [Fact]
    public async Task WithPacCopy_HandsPacACopyWithoutNullEntries_AndDeletesItAfterSuccess()
    {
        string? seen = null;
        string? content = null;

        await DeployCommand.WithPacSettingsCopyAsync(Resolved(), path =>
        {
            seen = path;
            content = File.ReadAllText(path);
            return Task.CompletedTask;
        }, NoCleanupFailure);

        content.Should().Contain("a_v").And.NotContain("a_clear");
        File.Exists(seen!).Should().BeFalse();
        Directory.Exists(Path.GetDirectoryName(seen!)).Should().BeFalse();
    }

    [Fact]
    public async Task WithPacCopy_IsOwnerOnly_WhereUnixModesExist()
    {
        if (OperatingSystem.IsWindows()) return;

        UnixFileMode? mode = null;
        await DeployCommand.WithPacSettingsCopyAsync(Resolved(), path =>
        {
            mode = File.GetUnixFileMode(path);
            return Task.CompletedTask;
        }, NoCleanupFailure);

        mode.Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [Fact]
    public async Task WithPacCopy_DeletesTheFolderWhenPacFails()
    {
        string? seen = null;

        var act = () => DeployCommand.WithPacSettingsCopyAsync(Resolved(), path =>
        {
            seen = path;
            throw new FlowlineException(ExitCode.BuildFailed, "pac failed");
        }, NoCleanupFailure);

        await act.Should().ThrowAsync<FlowlineException>();
        Directory.Exists(Path.GetDirectoryName(seen!)).Should().BeFalse();
    }

    [Fact]
    public async Task WithPacCopy_ACleanupFailure_IsReportedNotThrown()
    {
        if (OperatingSystem.IsWindows()) return;

        string? folder = null;
        string? reported = null;

        try
        {
            var act = () => DeployCommand.WithPacSettingsCopyAsync(Resolved(), path =>
            {
                folder = Path.GetDirectoryName(path)!;
                // A folder whose entries can't be removed makes the delete fail.
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                return Task.CompletedTask;
            }, (leftOver, _) => reported = leftOver);

            await act.Should().NotThrowAsync();
            reported.Should().Be(folder);
        }
        finally
        {
            if (folder is not null && Directory.Exists(folder))
            {
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task WithPacCopy_DeletesTheFolderOnCancellation()
    {
        string? seen = null;

        var act = () => DeployCommand.WithPacSettingsCopyAsync(Resolved(), path =>
        {
            seen = path;
            throw new OperationCanceledException();
        }, NoCleanupFailure);

        await act.Should().ThrowAsync<OperationCanceledException>();
        Directory.Exists(Path.GetDirectoryName(seen!)).Should().BeFalse();
    }
}
