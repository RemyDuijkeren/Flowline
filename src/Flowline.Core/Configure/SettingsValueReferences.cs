using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Flowline.Core.Configure;

/// <summary>
/// Resolves <c>${NAME}</c> references in a settings file, so a committed file can name a value it does not hold.
/// </summary>
/// <remarks>
/// Pure: the caller supplies the variable lookup and, when the run can ask, the prompt. That keeps the rule
/// testable without a terminal and lets every command that applies a settings file share it.
///
/// Every other <c>${...}</c> form is refused rather than passed through as text. A form Flowline does not
/// read today, such as <c>${OS.NAME}</c> or a namespaced source, may get a meaning later; refusing it now is
/// what keeps adding that meaning from changing what an existing file applies.
/// </remarks>
public static partial class SettingsValueReferences
{
    /// <summary>The fields where a reference is allowed. Everything else in the file is applied as written.</summary>
    /// <remarks>The same pairs as <see cref="SettingsFileDeclaration"/> maps for the two value kinds.</remarks>
    static readonly (string Section, string NameProperty, string ValueProperty)[] InjectableFields =
    [
        (SettingsSectionEntries.EnvironmentVariables, "SchemaName", "Value"),
        (SettingsSectionEntries.ConnectionReferences, "LogicalName", "ConnectionId"),
    ];

    [GeneratedRegex(@"\$\{(?<body>[^}]*)(?<closingBrace>\})?")]
    private static partial Regex ReferencePattern();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex NamePattern();

    /// <summary>Whether a value contains anything written as a reference, readable or not.</summary>
    public static bool HasReference(string? value) => value?.Contains("${", StringComparison.Ordinal) == true;

    /// <summary>The variable names a value refers to, distinct, in the order they appear.</summary>
    public static IReadOnlyList<string> NamesIn(string value) =>
        ReferencePattern().Matches(value)
            .Where(IsReadable)
            .Select(m => m.Groups["body"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    static bool IsReadable(Match reference) =>
        reference.Groups["closingBrace"].Success && NamePattern().IsMatch(reference.Groups["body"].Value);

    static bool IsUnreadable(string value) => ReferencePattern().Matches(value).Any(m => !IsReadable(m));

    /// <summary>Replaces every reference in one value, given a value for each name it uses.</summary>
    static string Substitute(string value, IReadOnlyDictionary<string, string> values) =>
        ReferencePattern().Replace(value, m => values[m.Groups["body"].Value]);

    /// <summary>
    /// The value a reference stands for right now, read from the environment without asking. Null when a
    /// name is unset or the reference can't be read, since then nobody can say what the next apply writes.
    /// </summary>
    public static string? ResolveFromEnvironment(string value, Func<string, string?> lookup)
    {
        if (IsUnreadable(value)) return null;

        var values = NamesIn(value).ToDictionary(n => n, n => lookup(n), StringComparer.Ordinal);
        return values.Values.Any(string.IsNullOrEmpty) ? null : Substitute(value, values!);
    }

    /// <summary>
    /// Returns a copy of the document with every reference replaced by its value.
    /// </summary>
    /// <param name="lookup">Reads a variable; null or empty counts as unset.</param>
    /// <param name="prompt">
    /// Asks for one variable, given the entries that use it. Null when the run can't ask, so an unset
    /// variable fails instead.
    /// </param>
    /// <exception cref="FlowlineException">
    /// <see cref="ExitCode.ConfigInvalid"/> for a <c>${...}</c> that isn't a readable reference, checked before
    /// any variable is read. <see cref="ExitCode.ValidationFailed"/> naming every variable left without a value.
    /// Neither ever carries a value.
    /// </exception>
    public static SettingsDocument Resolve(
        SettingsDocument document,
        Func<string, string?> lookup,
        Func<string, IReadOnlyList<string>, string?>? prompt)
    {
        // A round trip through the writer is an exact copy, so the caller's document, the one a save would
        // write back, never holds a resolved value.
        var copy = SettingsFileReader.Parse(SettingsFileReader.Write(document));

        var entries = ReferencingEntries(copy);
        if (entries.Count == 0) return copy;

        var unreadable = entries
            .Where(e => IsUnreadable(e.Value))
            .Select(e => e.Label)
            .ToList();

        if (unreadable.Count > 0)
            throw new FlowlineException(ExitCode.ConfigInvalid,
                $"{string.Join(", ", unreadable)} {(unreadable.Count == 1 ? "has a ${...} reference" : "have ${...} references")} " +
                "Flowline can't read. Write each one as ${NAME}, using letters, digits and underscores.");

        var usedBy = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var entry in entries)
            foreach (var name in NamesIn(entry.Value))
            {
                if (!usedBy.TryGetValue(name, out var labels)) usedBy[name] = labels = [];
                labels.Add(entry.Label);
            }

        // Every value is gathered, asked for included, before anything is substituted, so a run that is
        // missing one stops before it has applied any.
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, labels) in usedBy)
        {
            var value = lookup(name);
            if (string.IsNullOrEmpty(value)) value = prompt?.Invoke(name, labels);
            if (!string.IsNullOrEmpty(value)) values[name] = value;
        }

        var missing = usedBy.Keys.Where(n => !values.ContainsKey(n)).ToList();
        if (missing.Count > 0)
            throw new FlowlineException(ExitCode.ValidationFailed,
                $"No value for {string.Join(", ", missing.Select(n => $"{n} ({string.Join(", ", usedBy[n])})"))}. " +
                $"Set {(missing.Count == 1 ? "it as an environment variable" : "them as environment variables")}, " +
                "or run at a terminal to be asked.");

        foreach (var entry in entries)
            entry.Owner[entry.ValueProperty] = Substitute(entry.Value, values);

        return copy;
    }

    sealed record ReferencingEntry(JsonObject Owner, string ValueProperty, string Value, string Label);

    static List<ReferencingEntry> ReferencingEntries(SettingsDocument document) =>
        InjectableFields
            .SelectMany(field => SettingsSectionEntries.In(document, field.Section)
                .Select(entry => (field, entry, value: entry[field.ValueProperty]?.GetValue<string>())))
            .Where(x => HasReference(x.value))
            .Select(x => new ReferencingEntry(x.entry, x.field.ValueProperty, x.value!,
                $"{x.field.Section}: {x.entry[x.field.NameProperty]?.GetValue<string>()}"))
            .ToList();
}
