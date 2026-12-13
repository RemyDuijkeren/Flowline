using FluentAssertions;
using Flowline.Core;
using Flowline.Core.Configure;
using Xunit;

namespace Flowline.Core.Tests.Configure;

public class SettingsValueReferencesTests
{
    static SettingsDocument File(string variableValue, string connectionId = "") => SettingsFileReader.Parse($$"""
        {
          "EnvironmentVariables": [
            { "SchemaName": "cr123_ApiKey", "Value": {{System.Text.Json.JsonSerializer.Serialize(variableValue)}} }
          ],
          "ConnectionReferences": [
            { "LogicalName": "cr123_dataverse", "ConnectionId": {{System.Text.Json.JsonSerializer.Serialize(connectionId)}} }
          ],
          "CloudFlows": { "Nightly": false },
          "CopilotAgents": [ { "Name": "${NOT_SCANNED}" } ]
        }
        """);

    static Func<string, string?> Env(params (string Name, string Value)[] vars) =>
        name => vars.FirstOrDefault(v => v.Name == name).Value;

    static string ValueOf(SettingsDocument document) =>
        ConfigureApplyService.ReadValues(document, "EnvironmentVariables", "SchemaName", "Value").Single().Value;

    static string ConnectionOf(SettingsDocument document) =>
        ConfigureApplyService.ReadValues(document, "ConnectionReferences", "LogicalName", "ConnectionId").Single().Value;

    [Fact]
    public void Resolve_WholeValueReference_SubstitutesIntoCopyAndLeavesOriginal()
    {
        var original = File("${CRM_API_KEY}");

        var resolved = SettingsValueReferences.Resolve(original, Env(("CRM_API_KEY", "s3cr3t")), prompt: null);

        ValueOf(resolved).Should().Be("s3cr3t");
        ValueOf(original).Should().Be("${CRM_API_KEY}", "the file's own document must never hold a resolved value");
    }

    [Fact]
    public void Resolve_ReferencesInsideText_SubstitutesEach()
    {
        var resolved = SettingsValueReferences.Resolve(
            File("https://${API_HOST}/${API_PATH}/v2"), Env(("API_HOST", "api.contoso.com"), ("API_PATH", "crm")), prompt: null);

        ValueOf(resolved).Should().Be("https://api.contoso.com/crm/v2");
    }

    [Fact]
    public void Resolve_ConnectionIdReference_Substitutes()
    {
        var resolved = SettingsValueReferences.Resolve(
            File("plain", "${CONN_DV}"), Env(("CONN_DV", "shared-commondataser-1")), prompt: null);

        ConnectionOf(resolved).Should().Be("shared-commondataser-1");
    }

    [Theory]
    [InlineData("plain value")]
    [InlineData("price $5")]
    [InlineData("")]
    public void Resolve_NoReference_PassesThroughUnchanged(string value)
    {
        var resolved = SettingsValueReferences.Resolve(File(value), Env(), prompt: null);

        ValueOf(resolved).Should().Be(value);
    }

    [Fact]
    public void Resolve_OnlyTheTwoValueFieldsAreScanned()
    {
        var resolved = SettingsValueReferences.Resolve(File("plain"), Env(), prompt: null);

        resolved.CloudFlows.Should().ContainSingle(e => e.Name == "Nightly" && !e.Enabled);
        resolved.PassThrough["CopilotAgents"]!.ToJsonString().Should().Contain("${NOT_SCANNED}");
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Resolve_UnsetOrEmptyNonInteractive_ThrowsValidationFailedNamingEveryMissingVariable(string? present)
    {
        var lookup = present is null ? Env() : Env(("CRM_API_KEY", present));

        var act = () => SettingsValueReferences.Resolve(File("${CRM_API_KEY}", "${CONN_DV}"), lookup, prompt: null);

        var ex = act.Should().Throw<FlowlineException>().Which;
        ex.ExitCode.Should().Be(ExitCode.ValidationFailed);
        ex.Message.Should().Contain("CRM_API_KEY").And.Contain("CONN_DV")
            .And.Contain("cr123_ApiKey").And.Contain("cr123_dataverse");
    }

    [Fact]
    public void Resolve_MissingVariable_MessageNeverCarriesAResolvedValue()
    {
        var act = () => SettingsValueReferences.Resolve(
            File("${CRM_API_KEY}", "${CONN_DV}"), Env(("CONN_DV", "the-secret-id")), prompt: null);

        act.Should().Throw<FlowlineException>().Which.Message.Should().NotContain("the-secret-id");
    }

    [Fact]
    public void Resolve_Prompt_AskedOncePerNameAndOnlyForMissingNames()
    {
        var document = SettingsFileReader.Parse("""
            {
              "EnvironmentVariables": [
                { "SchemaName": "a", "Value": "${SHARED}" },
                { "SchemaName": "b", "Value": "${SHARED}-${PRESENT}" }
              ]
            }
            """);
        var asked = new List<string>();

        var resolved = SettingsValueReferences.Resolve(document, Env(("PRESENT", "p")), (name, _) =>
        {
            asked.Add(name);
            return "typed";
        });

        asked.Should().Equal("SHARED");
        ConfigureApplyService.ReadValues(resolved, "EnvironmentVariables", "SchemaName", "Value")
            .Select(v => v.Value).Should().Equal("typed", "typed-p");
    }

    [Fact]
    public void Resolve_PromptAnswersEmpty_ThrowsValidationFailed()
    {
        var act = () => SettingsValueReferences.Resolve(File("${CRM_API_KEY}"), Env(), (_, _) => "");

        act.Should().Throw<FlowlineException>().Which.ExitCode.Should().Be(ExitCode.ValidationFailed);
    }

    [Theory]
    [InlineData("${OS.CRM_KEY}")]
    [InlineData("${kv:vault/secret}")]
    [InlineData("${}")]
    [InlineData("${1ABC}")]
    [InlineData("before ${CRM_KEY")]
    public void Resolve_UnrecognisedReference_ThrowsConfigInvalidBeforeAnyLookupOrPrompt(string value)
    {
        var looked = false;

        var act = () => SettingsValueReferences.Resolve(File(value), name => { looked = true; return "x"; },
            (_, _) => { looked = true; return "x"; });

        var ex = act.Should().Throw<FlowlineException>().Which;
        ex.ExitCode.Should().Be(ExitCode.ConfigInvalid);
        ex.Message.Should().Contain("cr123_ApiKey");
        looked.Should().BeFalse();
    }

    [Theory]
    [InlineData("${CRM_KEY}", true)]
    [InlineData("a ${OS.X} b", true)]
    [InlineData("price $5", false)]
    [InlineData(null, false)]
    public void HasReference_DetectsAnyDollarBrace(string? value, bool expected) =>
        SettingsValueReferences.HasReference(value).Should().Be(expected);

    // What `settings set` compares against: the value the file will apply next time, read without asking.
    [Theory]
    [InlineData("https://${HOST}/api", "https://contoso.com/api")]
    [InlineData("${MISSING}", null)]
    [InlineData("${OS.HOST}", null)]
    [InlineData("${EMPTY}", null)]
    public void ResolveFromEnvironment_ResolvesOnlyWhenEveryNameIsSet(string value, string? expected) =>
        SettingsValueReferences.ResolveFromEnvironment(value, Env(("HOST", "contoso.com"), ("EMPTY", "")))
            .Should().Be(expected);

    [Fact]
    public void NamesIn_ReturnsDistinctNamesInOrder() =>
        SettingsValueReferences.NamesIn("${B}-${A}-${B}").Should().Equal("B", "A");
}
