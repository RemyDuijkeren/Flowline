using System.Text.Json.Nodes;
using FluentAssertions;
using Flowline.Core.Configure;

namespace Flowline.Core.Tests.Configure;

public class DeploySettingsFileTests : IDisposable
{
    readonly string _src = Directory.CreateTempSubdirectory("flowline-pkg-").FullName;

    public void Dispose() => Directory.Delete(_src, recursive: true);

    static SettingsDocument Doc(string json) => SettingsFileReader.Parse(json);

    void PackageHolds(string[] variables, string[] references)
    {
        foreach (var v in variables)
            Directory.CreateDirectory(Path.Combine(_src, "environmentvariabledefinitions", v));

        Directory.CreateDirectory(Path.Combine(_src, "Other"));
        var refs = string.Concat(references.Select(r => $"<connectionreference connectionreferencelogicalname=\"{r}\" />"));
        File.WriteAllText(Path.Combine(_src, "Other", "Customizations.xml"),
            $"<ImportExportXml><connectionreferences>{refs}</connectionreferences></ImportExportXml>");
    }

    [Fact]
    public void WithoutEntriesMissingFrom_DropsVariablesAndReferencesTheTargetLacks_AndLeavesTheOriginal()
    {
        var doc = Doc("""
            {
              "EnvironmentVariables": [ { "SchemaName": "a_there", "Value": "1" }, { "SchemaName": "a_new", "Value": "2" } ],
              "ConnectionReferences": [ { "LogicalName": "a_conn_there", "ConnectionId": "x" }, { "LogicalName": "a_conn_new", "ConnectionId": "y" } ]
            }
            """);
        var inventory = new SolutionInventory([
            new InventoryComponent(ConfigurableComponentKind.EnvironmentVariable, "a_there", Guid.NewGuid(), null),
            new InventoryComponent(ConfigurableComponentKind.ConnectionReference, "a_conn_there", Guid.NewGuid(), null),
        ]);

        var (preview, notInTarget) = DeploySettingsFile.WithoutEntriesMissingFrom(doc, inventory);

        notInTarget.Should().BeEquivalentTo("a_new", "a_conn_new");
        var json = SettingsFileReader.Write(preview);
        json.Should().Contain("a_there").And.Contain("a_conn_there").And.NotContain("a_new").And.NotContain("a_conn_new");
        SettingsFileReader.Write(doc).Should().Contain("a_new").And.Contain("a_conn_new");
    }

    [Fact]
    public void ToPacJson_LeavesOutNullVariablesAndKeepsTheRest()
    {
        var doc = Doc("""
            {
              "EnvironmentVariables": [
                { "SchemaName": "a_keep", "Value": "1" },
                { "SchemaName": "a_clear", "Value": null }
              ],
              "ConnectionReferences": [ { "LogicalName": "a_conn", "ConnectionId": "abc" } ],
              "ProcessOwner": "me@contoso.com",
              "CloudFlows": { "flow_one": true }
            }
            """);

        var json = JsonNode.Parse(DeploySettingsFile.ToPacJson(doc))!.AsObject();

        var variables = json["EnvironmentVariables"]!.AsArray();
        variables.Should().ContainSingle();
        variables[0]!["SchemaName"]!.GetValue<string>().Should().Be("a_keep");
        json["ConnectionReferences"]!.AsArray().Should().ContainSingle();
        json.ContainsKey("ProcessOwner").Should().BeTrue();
        json.ContainsKey("CloudFlows").Should().BeTrue();
        // The document the apply later reads still holds the clear.
        doc.PassThrough["EnvironmentVariables"]!.AsArray().Should().HaveCount(2);
    }

    [Fact]
    public void ValidateAgainstPackage_DeclaredNotInPackage_FailsListingThemAll()
    {
        PackageHolds(["a_here"], ["a_conn"]);
        var doc = Doc("""
            {
              "EnvironmentVariables": [ { "SchemaName": "a_here", "Value": "1" }, { "SchemaName": "a_gone", "Value": "1" } ],
              "ConnectionReferences": [ { "LogicalName": "a_conn", "ConnectionId": "x" }, { "LogicalName": "a_noconn", "ConnectionId": "x" } ]
            }
            """);

        var act = () => DeploySettingsFile.ValidateAgainstPackage(doc, _src, "settings.json");

        var ex = act.Should().Throw<FlowlineException>().Which;
        ex.ExitCode.Should().Be(ExitCode.ValidationFailed);
        ex.Message.Should().Contain("a_gone").And.Contain("a_noconn").And.Contain("settings.json")
            .And.NotContain("a_here").And.NotContain("a_conn,");
    }

    [Fact]
    public void ValidateAgainstPackage_EverythingInPackage_Passes()
    {
        PackageHolds(["a_here"], ["a_conn"]);
        var doc = Doc("""
            {
              "EnvironmentVariables": [ { "SchemaName": "A_Here", "Value": null } ],
              "ConnectionReferences": [ { "LogicalName": "a_conn", "ConnectionId": "x" } ]
            }
            """);

        DeploySettingsFile.ValidateAgainstPackage(doc, _src, "settings.json");
    }
}
