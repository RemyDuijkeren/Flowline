using Flowline.Core.MsBuild;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Flowline.Core.Configure;

/// <summary>Parses and writes a settings file, preserving every section Flowline does not own.</summary>
/// <remarks>
/// Pure: no console, no Dataverse, no disk beyond the two file helpers. That is what lets the whole
/// read-modify-write contract be tested without a live environment or a `pac` on the path.
/// </remarks>
public static class SettingsFileReader
{
    /// <summary>Parses settings-file JSON into its typed and pass-through halves.</summary>
    /// <exception cref="FlowlineException">
    /// <see cref="ExitCode.ConfigInvalid"/> when the text is not a JSON object, or a Flowline-owned section
    /// is not shaped the way this reader requires (KTD1).
    /// </exception>
    public static SettingsDocument Parse(string json)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json, documentOptions: CommentSkipping);
        }
        catch (JsonException ex)
        {
            // The position, not the parser's message: that message quotes the rest of the document back,
            // so a file holding connection ids and variable values printed all of them to the terminal and
            // into the run log on any syntax error.
            throw new FlowlineException(ExitCode.ConfigInvalid,
                $"The settings file isn't valid JSON — line {ex.LineNumber + 1}, position {ex.BytePositionInLine + 1}. " +
                "Fix it, or re-run 'flowline settings capture <env>' to rewrite it.", ex);
        }

        if (root is not JsonObject obj)
            throw new FlowlineException(ExitCode.ConfigInvalid,
                "The settings file must contain a JSON object at its root.");

        // Inherited from the source, like property order below. PAC writes CRLF; a file with no line
        // ending of its own (a single-line file, or one Flowline is creating) gets LF.
        var document = new SettingsDocument
        {
            NewLine = json.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n",
            ProcessOwner = obj.TryGetPropertyValue(SettingsDocument.ProcessOwnerProperty, out var owner)
                ? ReadProcessOwner(owner)
                : null,
        };

        foreach (var property in obj.ToList())
        {
            // Detach before storing: a JsonNode keeps a parent pointer, and re-parenting a still-attached
            // node into the output object throws at write time rather than at read time.
            obj.Remove(property.Key);
            var value = property.Value;

            switch (property.Key)
            {
                case SettingsDocument.CloudFlowsProperty:
                    ReadStateEntries(value, property.Key, document.CloudFlows);
                    break;
                case SettingsDocument.WorkflowsProperty:
                    ReadStateEntries(value, property.Key, document.Workflows);
                    break;
                case SettingsDocument.BusinessRulesProperty:
                    ReadStateEntries(value, property.Key, document.BusinessRules);
                    break;
                case SettingsDocument.BusinessProcessFlowsProperty:
                    ReadStateEntries(value, property.Key, document.BusinessProcessFlows);
                    break;
                case SettingsDocument.ActionsProperty:
                    ReadStateEntries(value, property.Key, document.Actions);
                    break;
                case SettingsDocument.FormsProperty:
                    ReadStateEntries(value, property.Key, document.Forms);
                    break;
                case SettingsDocument.ViewsProperty:
                    ReadStateEntries(value, property.Key, document.Views);
                    break;
                case SettingsDocument.PluginStepsProperty:
                    ReadStateEntries(value, property.Key, document.PluginSteps);
                    break;
                case SettingsDocument.ProcessOwnerProperty:
                    break;
                default:
                    document.PassThrough[property.Key] = value;
                    break;
            }
        }

        return document;
    }

    /// <summary>True when the file text holds <c>//</c> or <c>/* */</c> comments, which a rewrite drops.</summary>
    /// <remarks>
    /// A strict re-parse rather than a scan: the parser knows a <c>//</c> inside a string is not a comment.
    /// Text that fails to parse even with comments skipped has a syntax error, not comments, and reports none.
    /// </remarks>
    public static bool HasComments(string json)
    {
        try
        {
            using var _ = JsonDocument.Parse(json);
            return false;
        }
        catch (JsonException)
        {
            try
            {
                using var _ = JsonDocument.Parse(json, CommentSkipping);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }

    static readonly JsonDocumentOptions CommentSkipping = new() { CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Serializes a document back to settings-file JSON.</summary>
    /// <remarks>
    /// Order is inherited from the source, not imposed (R12c). Sorting would reorder every file
    /// `pac solution create-settings` already wrote, turning the first pull into a whole-file diff — the
    /// exact churn R12c exists to prevent. What R12c actually requires is that a second pull against an
    /// unchanged environment produce identical bytes, and preserving order gives that: same file in, same
    /// file out. New entries append rather than sorting themselves into the middle.
    ///
    /// Line endings are inherited for the same reason, and no trailing newline is written — both match what
    /// PAC produces.
    /// </remarks>
    public static string Write(SettingsDocument document)
    {
        var obj = new JsonObject();

        foreach (var pair in document.PassThrough)
            obj[pair.Key] = pair.Value?.DeepClone();

        // After PAC's sections and before Flowline's state sections, which is where a hand-written line
        // lands in practice. A file that puts it elsewhere is reordered once, on the first write.
        if (document.ProcessOwner is { } owner)
            obj[SettingsDocument.ProcessOwnerProperty] = owner.Value;

        if (document.CloudFlows.Count > 0)
            obj[SettingsDocument.CloudFlowsProperty] = WriteStateEntries(document.CloudFlows);

        if (document.Workflows.Count > 0)
            obj[SettingsDocument.WorkflowsProperty] = WriteStateEntries(document.Workflows);

        if (document.BusinessRules.Count > 0)
            obj[SettingsDocument.BusinessRulesProperty] = WriteStateEntries(document.BusinessRules);

        if (document.BusinessProcessFlows.Count > 0)
            obj[SettingsDocument.BusinessProcessFlowsProperty] = WriteStateEntries(document.BusinessProcessFlows);

        if (document.Actions.Count > 0)
            obj[SettingsDocument.ActionsProperty] = WriteStateEntries(document.Actions);

        if (document.Forms.Count > 0)
            obj[SettingsDocument.FormsProperty] = WriteStateEntries(document.Forms);

        if (document.Views.Count > 0)
            obj[SettingsDocument.ViewsProperty] = WriteStateEntries(document.Views);

        if (document.PluginSteps.Count > 0)
            obj[SettingsDocument.PluginStepsProperty] = WriteStateEntries(document.PluginSteps);

        return obj.ToJsonString(SettingsDocument.OptionsFor(document.NewLine));
    }

    /// <summary>Reads a settings file from disk.</summary>
    /// <exception cref="FlowlineException"><see cref="ExitCode.NotFound"/> when the file is absent.</exception>
    public static SettingsDocument Read(string path)
    {
        if (!File.Exists(path))
            throw new FlowlineException(ExitCode.NotFound,
                $"No settings file at '{path}'. Run 'flowline settings capture <env>' to create one.");

        return Parse(File.ReadAllText(path));
    }

    /// <summary>Writes a settings file to disk, creating its folder when needed.</summary>
    /// <remarks>
    /// Written to a sibling temp file and moved into place, following
    /// <c>MsBuildSolutionWriter.ReplaceFileAsync</c>. A pull overwrites a file the team has committed and
    /// filled in by hand, so a write that failed halfway would destroy work no re-run can reconstruct.
    /// The move leaves the previous file intact until the replacement is complete on disk.
    ///
    /// Returns true when the file it replaced had comments, which the rewrite drops. Flowline keeps no
    /// comments on write, so the caller tells the user. A file that is new, or unreadable as text, has none.
    /// </remarks>
    public static bool Save(SettingsDocument document, string path)
    {
        var droppedComments = File.Exists(path) && HasComments(File.ReadAllText(path));

        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);

        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, Write(document));
            File.Move(temp, path, overwrite: true);
            return droppedComments;
        }
        catch
        {
            if (File.Exists(temp)) File.Delete(temp);
            throw;
        }
    }

    /// <summary>Reads one Flowline-owned section: a map of component name to true or false.</summary>
    /// <remarks>
    /// A map rather than an array of <c>{ Name, Enabled }</c> objects, because this is the half of the file
    /// people hand-edit and a solution runs to dozens of flows.
    ///
    /// Duplicate keys are the one thing the map shape gives up over an array, and `JsonNode.Parse` resolves
    /// them silently before this method sees the object. That is the same last-one-wins a duplicated key gets
    /// in every other JSON config, so it is left alone rather than guarded against with a re-parse.
    /// </remarks>
    static void ReadStateEntries(JsonNode? node, string section, IList<ComponentStateEntry> into)
    {
        if (node is null)
            return;

        if (node is not JsonObject map)
            throw new FlowlineException(ExitCode.ConfigInvalid,
                $"The settings file's '{section}' section must map each name to true or false.");

        foreach (var (name, value) in map)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new FlowlineException(ExitCode.ConfigInvalid,
                    $"An entry in '{section}' has no name.");

            if (value is not JsonValue state || !state.TryGetValue<bool>(out var isEnabled))
                throw new FlowlineException(ExitCode.ConfigInvalid,
                    $"'{name}' in '{section}' needs a value of true or false.");

            into.Add(new ComponentStateEntry(name, isEnabled));
        }
    }

    static ProcessOwner ReadProcessOwner(JsonNode? node)
    {
        var text = node is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

        return (text is null ? null : ProcessOwner.TryParse(text))
            ?? throw new FlowlineException(ExitCode.ConfigInvalid,
                $"'{SettingsDocument.ProcessOwnerProperty}' needs a user's UPN (name@contoso.com) or an application user's application ID (a GUID).");
    }

    static JsonObject WriteStateEntries(IEnumerable<ComponentStateEntry> entries)
    {
        var map = new JsonObject();

        foreach (var entry in entries)
            map[entry.Name] = entry.Enabled;

        return map;
    }
}
