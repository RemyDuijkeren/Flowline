namespace Flowline.Core.Configure;

/// <summary>What a template refresh produced, and what the run should say about it.</summary>
/// <param name="Document">The merged document, ready to write.</param>
/// <param name="Added">Keys that appeared since the existing template was written (R17).</param>
/// <param name="Dropped">
/// Entries the existing template declares whose component the solution no longer holds. Left out of the
/// rewritten file, as `pac solution create-settings` would not list them.
/// </param>
public sealed record TemplateMergeResult(
    SettingsDocument Document,
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Dropped);

/// <summary>
/// Builds the shared, un-suffixed settings template from the unpacked solution alone (R17, KTD14).
/// </summary>
/// <remarks>
/// This is <see cref="ConfigurePullService"/>'s merge with the live-state input removed: same skeleton, same
/// "existing file wins" rule, but no service, no inventory and no connection — the key list comes entirely
/// from the unpacked solution `pac solution create-settings` already read, and every value stays empty
/// unless the existing file already filled it in. That is what makes a shared file any environment can fall
/// back to safe to write automatically (KTD14): an unfilled key never writes anything. Apply refuses an empty
/// variable value before connecting and leaves an empty connection id alone.
///
/// The three Flowline-owned state sections never enter the merged document — this only ever touches the
/// EnvironmentVariables and ConnectionReferences entries in <see cref="SettingsDocument.PassThrough"/>, and
/// the new document's typed CloudFlows/Workflows/PluginSteps lists stay at their empty default, so
/// <see cref="SettingsFileReader.Write"/> omits them. A flow's state is a boolean with no inert form, so
/// listing one at all would declare it, and DEV is exactly where flows are switched off. Every other
/// pass-through section — including one PAC adds later, such as CopilotAgents — is carried through
/// untouched, same as the capture path.
/// </remarks>
public static class SettingsTemplateService
{

    /// <summary>Merges the PAC skeleton into the existing shared template, with no live state.</summary>
    public static TemplateMergeResult Merge(SettingsDocument skeleton, SettingsDocument? existing)
    {
        var added = new List<string>();
        var dropped = new List<string>();

        var document = new SettingsDocument
        {
            // Inherited like the capture path (R12c): a re-run against an unchanged solution should not
            // rewrite every line of a file someone already committed.
            NewLine = existing?.NewLine ?? skeleton.NewLine,
            // Carried, never derived: the skeleton knows nothing of it, and capture never picks an owner.
            ProcessOwner = existing?.ProcessOwner,
        };

        foreach (var section in skeleton.PassThrough)
            document.PassThrough[section.Key] = section.Value?.DeepClone();

        FillSection(document, existing, SettingsSectionEntries.EnvironmentVariables, "SchemaName", "Value", added);
        FillSection(document, existing, SettingsSectionEntries.ConnectionReferences, "LogicalName", "ConnectionId", added);

        SettingsSectionEntries.NameVanished(document, existing, SettingsSectionEntries.EnvironmentVariables, "SchemaName", dropped);
        SettingsSectionEntries.NameVanished(document, existing, SettingsSectionEntries.ConnectionReferences, "LogicalName", dropped);

        return new TemplateMergeResult(document, added, dropped);
    }

    static void FillSection(
        SettingsDocument document, SettingsDocument? existing, string section, string nameProperty, string valueProperty,
        List<string> added)
    {
        foreach (var entry in SettingsSectionEntries.In(document, section))
        {
            var name = entry[nameProperty]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name)) continue;

            if (section == SettingsSectionEntries.EnvironmentVariables)
            {
                if (SettingsSectionEntries.TryCarryVariableValue(entry, existing, name)) continue;
            }
            else
            {
                var declared = SettingsSectionEntries.ExistingValue(existing, section, nameProperty, name, valueProperty);
                if (!string.IsNullOrWhiteSpace(declared))
                {
                    entry[valueProperty] = declared;
                    continue;
                }
            }

            entry[valueProperty] = string.Empty;

            if (!SettingsSectionEntries.Declares(existing, section, nameProperty, name))
                added.Add($"{section}: {name}");
        }
    }
}
