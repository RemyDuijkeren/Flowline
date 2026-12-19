using FluentAssertions;
using Flowline.Core.Configure;

namespace Flowline.Core.Tests.Configure;

/// <summary>
/// The interactive set offers to add a value the file doesn't mention, and to stop declaring one it does.
/// Both have to work for variables and connection references, not only for state sections.
/// </summary>
public class SettingsFileDeclarationTests
{
    [Fact]
    public void DeclareValue_AddsAMissingVariable()
    {
        var document = SettingsFileReader.Parse("""{ "EnvironmentVariables": [ { "SchemaName": "contoso_Other", "Value": "x" } ] }""");

        SettingsFileDeclaration.DeclareValue(document, ConfigurableComponentKind.EnvironmentVariable, "contoso_ApiUrl", "https://api")
            .Should().BeTrue();

        SettingsFileDeclaration.DeclaredValue(document, ConfigurableComponentKind.EnvironmentVariable, "contoso_ApiUrl")
            .Should().Be("https://api");
    }

    [Fact]
    public void DeclareValue_AddsTheSectionWhenTheFileHasNone()
    {
        var document = SettingsFileReader.Parse("{}");

        SettingsFileDeclaration.DeclareValue(document, ConfigurableComponentKind.ConnectionReference, "contoso_Mailbox", "a1b2c3")
            .Should().BeTrue();

        SettingsFileReader.Write(document).Should().Contain("\"LogicalName\": \"contoso_Mailbox\"")
            .And.Contain("\"ConnectionId\": \"a1b2c3\"");
    }

    [Fact]
    public void DeclareValue_AddsAClearedVariableAsNull()
    {
        var document = SettingsFileReader.Parse("{}");

        SettingsFileDeclaration.DeclareValue(document, ConfigurableComponentKind.EnvironmentVariable, "contoso_ApiUrl",
            SingleComponentService.ClearValue).Should().BeTrue();

        SettingsFileDeclaration.DeclaresClear(document, ConfigurableComponentKind.EnvironmentVariable, "contoso_ApiUrl")
            .Should().BeTrue();
    }

    [Fact]
    public void Remove_DropsAVariableEntry()
    {
        var document = SettingsFileReader.Parse(
            """{ "EnvironmentVariables": [ { "SchemaName": "contoso_ApiUrl", "Value": "x" }, { "SchemaName": "contoso_Other", "Value": "y" } ] }""");

        SettingsFileDeclaration.Remove(document, ConfigurableComponentKind.EnvironmentVariable, "CONTOSO_APIURL").Should().BeTrue();

        SettingsFileDeclaration.DeclaredValue(document, ConfigurableComponentKind.EnvironmentVariable, "contoso_ApiUrl").Should().BeNull();
        SettingsFileDeclaration.DeclaredValue(document, ConfigurableComponentKind.EnvironmentVariable, "contoso_Other").Should().Be("y");
    }

    [Fact]
    public void Remove_AnEntryTheFileDoesNotHave_ReportsNothingRemoved() =>
        SettingsFileDeclaration.Remove(SettingsFileReader.Parse("{}"), ConfigurableComponentKind.ConnectionReference, "contoso_Mailbox")
            .Should().BeFalse();

    [Fact]
    public void Remove_StillDropsAStateEntry()
    {
        var document = SettingsFileReader.Parse("""{ "CloudFlows": { "Nightly": false } }""");

        SettingsFileDeclaration.Remove(document, ConfigurableComponentKind.CloudFlow, "Nightly").Should().BeTrue();

        SettingsFileDeclaration.DeclaredState(document, ConfigurableComponentKind.CloudFlow, "Nightly").Should().BeNull();
    }
}
