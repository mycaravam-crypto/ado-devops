namespace AdoCli.Cli;

using AdoCli.Api;

/// <summary>Canonical reporting types, with localized names and explicit custom aliases.</summary>
public sealed class WorkItemTypeClassifier
{
    private readonly Dictionary<string, string> aliases = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] StandardTypes = ["User Story", "Test Case", "Bug", "Task", "Feature", "Epic"];
    private const string Prefix = "Microsoft.VSTS.WorkItemTypes.";

    public WorkItemTypeClassifier(IEnumerable<WorkItemTypeInfo>? metadata = null, string? overrides = null)
    {
        foreach (var type in StandardTypes)
        {
            aliases[type] = type;
            aliases[Prefix + type.Replace(" ", "")] = type;
        }
        aliases["Fehler"] = "Bug";
        aliases["Aufgabe"] = "Task";
        aliases["Testfall"] = "Test Case";
        aliases["Benutzerstory"] = "User Story";
        aliases["Anwenderstory"] = "User Story";
        aliases["Userstory"] = "User Story";
        foreach (var item in metadata ?? [])
            if (!string.IsNullOrWhiteSpace(item.Name) && item.ReferenceName is { } reference &&
                reference.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) &&
                aliases.TryGetValue(reference, out var canonical))
                aliases[item.Name.Trim()] = canonical;
        foreach (var entry in (overrides ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pair = entry.Split('=', 2, StringSplitOptions.TrimEntries);
            var target = pair.Length == 2 ? StandardTypes.FirstOrDefault(t => t.Equals(pair[1], StringComparison.OrdinalIgnoreCase)) : null;
            if (pair.Length != 2 || pair[0].Length == 0 || target is null)
                throw AdoException.Usage("--type-aliases expects Name=Canonical Type pairs, separated by commas");
            aliases[pair[0]] = target;
        }
    }

    public string Normalize(string type) => aliases.GetValueOrDefault(type.Trim(), type.Trim());
    public string TypeOf(WorkItem item) => Normalize(item.Field("System.WorkItemType"));
}
