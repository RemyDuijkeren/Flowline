using System.Text.Json.Nodes;
using Flowline.Core.OrphanCleanup;

namespace Flowline.Core.Configure;

/// <summary>What deploy does with a settings file before and while pac imports with it.</summary>
public static class DeploySettingsFile
{
    /// <summary>
    /// The file text pac receives: the whole document, minus every environment variable whose Value is null.
    /// </summary>
    /// <remarks>
    /// pac rejects a null Value, and null means clear, which pac cannot do. The apply after the import clears it.
    /// The caller's document is not changed.
    /// </remarks>
    public static string ToPacJson(SettingsDocument document)
    {
        var copy = SettingsFileReader.Parse(SettingsFileReader.Write(document));

        if (copy.PassThrough.TryGetValue(SettingsSectionEntries.EnvironmentVariables, out var node) && node is JsonArray array)
            foreach (var entry in array.OfType<JsonObject>().ToList())
                if (SettingsSectionEntries.ReadValue(entry, "Value").Kind == DeclaredValueKind.Null)
                    array.Remove(entry);

        return SettingsFileReader.Write(copy);
    }

    /// <summary>
    /// Checks that the unpacked package holds every environment variable and connection reference the file declares.
    /// </summary>
    /// <remarks>
    /// Against the package, not the target: a component the import adds is valid.
    /// </remarks>
    /// <exception cref="FlowlineException"><see cref="ExitCode.ValidationFailed"/> naming each missing entry.</exception>
    public static void ValidateAgainstPackage(SettingsDocument document, string unpackedSrcRoot, string settingsFile)
    {
        var variables = ComponentClassifier.ScanEnvironmentVariableSchemaNames(unpackedSrcRoot);
        var references = ComponentClassifier.ScanConnectionReferenceLogicalNames(unpackedSrcRoot);

        var missing = ConfigureApplyService.ReadValues(document, SettingsSectionEntries.EnvironmentVariables, "SchemaName", "Value")
            .Where(v => !variables.Contains(v.Name))
            .Concat(ConfigureApplyService.ReadValues(document, SettingsSectionEntries.ConnectionReferences, "LogicalName", "ConnectionId")
                .Where(r => !references.Contains(r.Name)))
            .Select(d => d.Name)
            .ToList();

        if (missing.Count == 0) return;

        throw new FlowlineException(ExitCode.ValidationFailed,
            $"{settingsFile} names {string.Join(", ", missing)}, which {(missing.Count == 1 ? "isn't" : "aren't")} in the package being deployed. " +
            "Delete the entry from the file, or add the component to the solution first.");
    }

    /// <summary>
    /// A copy of the document without the variables and connection references the target does not hold yet,
    /// and the names removed.
    /// </summary>
    /// <remarks>
    /// For a dry run, which previews the apply before the import: a component the package adds is not in the
    /// target, and apply refuses a file that names one. Only these two sections, because the package check
    /// has already shown that each entry in them is in the package. A flow or step missing from the target
    /// could as well be a stale name, so those stay and are reported as skipped.
    /// </remarks>
    public static (SettingsDocument Document, IReadOnlyList<string> NotInTarget) WithoutEntriesMissingFrom(
        SettingsDocument document, SolutionInventory inventory)
    {
        var copy = SettingsFileReader.Parse(SettingsFileReader.Write(document));
        var removed = new List<string>();

        void Prune(string section, string nameProperty, ConfigurableComponentKind kind)
        {
            if (!copy.PassThrough.TryGetValue(section, out var node) || node is not JsonArray array) return;

            foreach (var entry in array.OfType<JsonObject>().ToList())
                if (entry[nameProperty]?.GetValue<string>() is { } name && inventory.Match(kind, name).NotFound)
                {
                    array.Remove(entry);
                    removed.Add(name);
                }
        }

        Prune(SettingsSectionEntries.EnvironmentVariables, "SchemaName", ConfigurableComponentKind.EnvironmentVariable);
        Prune(SettingsSectionEntries.ConnectionReferences, "LogicalName", ConfigurableComponentKind.ConnectionReference);

        return (copy, removed);
    }
}
