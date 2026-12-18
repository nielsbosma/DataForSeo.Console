using System.ComponentModel;
using System.Text.Json;
using DataForSeo.Console.Catalog;
using DataForSeo.Console.Infrastructure;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Commands;

/// <summary>
/// Everything the catalog knows about one endpoint: its fields with type, whether they are
/// required, and DataForSEO's own description, plus a ready-to-run example. Local only.
/// </summary>
public sealed class DescribeCommand : Command<DescribeCommand.Settings>
{
    public sealed class Settings : LocalSettings
    {
        [CommandArgument(0, "<ENDPOINT>")]
        [Description("Command words or API path, e.g. 'serp google organic live advanced' or serp/google/organic/live/advanced")]
        public string[] Endpoint { get; init; } = [];

        [CommandOption("--brief")]
        [Description("One line per field instead of the full descriptions")]
        public bool Brief { get; init; }
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        settings.ApplyOutputMode();

        var node = EndpointCatalog.Find(settings.Endpoint)
            ?? throw DataForSeoException.NotFound(
                $"No endpoint matches '{string.Join(" ", settings.Endpoint)}'.",
                "Search the catalog: dataforseo endpoints --search <words>");

        if (node.Leaf is null)
        {
            // A branch, e.g. "serp google": show what is under it rather than failing.
            var under = node.AllLeaves().Select(EndpointsCommand.Entry).ToList();
            Output.WriteObject(new Dictionary<string, object?>
            {
                ["branch"] = "dataforseo " + string.Join(" ", node.Words),
                ["endpoints"] = under,
                ["count"] = under.Count
            });
            return 0;
        }

        Output.WriteObject(Describe(node.Leaf, settings.Brief));
        return 0;
    }

    private static Dictionary<string, object?> Describe(EndpointLeaf leaf, bool brief)
    {
        var e = leaf.Primary;
        var result = new Dictionary<string, object?>
        {
            ["command"] = EndpointsCommand.Usage(leaf),
            ["method"] = e.Method,
            ["path"] = leaf.Variants.Count == 1 ? e.Path : leaf.Variants.Select(v => v.Path).ToList(),
            ["url"] = "https://api.dataforseo.com/v3/" + e.Path,
            ["docs"] = e.Docs,
            ["group"] = e.Group,
            ["summary"] = e.Summary
        };

        if (!brief) result["description"] = e.Description;

        if (e.PathParams is { Length: > 0 })
            result["arguments"] = e.PathParams.Select(p => new Dictionary<string, object?>
            {
                ["name"] = p.Name,
                ["required"] = leaf.Kind != ArgKind.OptionalCountry,
                ["description"] = brief ? FirstLine(p.Description) : p.Description,
                ["example"] = p.Example
            }).ToList();

        if (e.QueryParams is { Length: > 0 })
            result["query"] = e.QueryParams.Select(p => new Dictionary<string, object?>
            {
                ["name"] = p.Name,
                ["type"] = p.Type,
                ["description"] = brief ? FirstLine(p.Description) : p.Description
            }).ToList();

        if (e.IsPost)
        {
            result["fields"] = e.AllFields.Select(f => brief
                ? (object)$"{f.Name} ({Type(f)}{(f.Required == "no" ? "" : ", " + (f.IsRequired ? "required" : "conditionally required"))}): {f.Summary}"
                : new Dictionary<string, object?>
                {
                    ["name"] = f.Name,
                    ["type"] = Type(f),
                    ["required"] = f.Required,
                    ["summary"] = f.Summary,
                    ["description"] = f.Description
                }).ToList();

            if (e.Example is { ValueKind: JsonValueKind.Array } example)
            {
                result["example"] = Json.ToObject(example);
                result["exampleCommand"] = ExampleCommand(leaf, example);
            }
            result["billing"] = "Billed per task; the response's cost field says what the call cost.";
        }
        else
        {
            result["exampleCommand"] = EndpointsCommand.Usage(leaf).Replace("<ID>", "<task-id>") + " -a <account>";
        }

        return result;
    }

    private static string Type(Field f) => f.Type == "array" && f.Items is not null ? $"array of {f.Items}" : f.Type;

    private static string FirstLine(string text) => text.Split('\n')[0];

    /// <summary>Turns the spec's example body into the --set flags that produce it.</summary>
    private static string ExampleCommand(EndpointLeaf leaf, JsonElement example)
    {
        var task = example.EnumerateArray().FirstOrDefault();
        var parts = new List<string> { leaf.CommandLine, "-a <account>" };
        if (task.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in task.EnumerateObject())
            {
                var value = p.Value.ValueKind switch
                {
                    JsonValueKind.String => p.Value.GetString()!,
                    JsonValueKind.Array when p.Value.EnumerateArray().All(i => i.ValueKind is JsonValueKind.String or JsonValueKind.Number) &&
                                             p.Value.EnumerateArray().All(i => !i.ToString().Contains(',')) &&
                                             p.Value.GetArrayLength() > 0 =>
                        string.Join(",", p.Value.EnumerateArray().Select(i => i.ToString())),
                    JsonValueKind.Array or JsonValueKind.Object => null,
                    _ => p.Value.GetRawText()
                };
                parts.Add(value is null
                    ? $"--set {p.Name}:={Quote(p.Value.GetRawText())}"
                    : $"--set {p.Name}={Quote(value)}");
            }
        }
        return string.Join(" ", parts);
    }

    private static string Quote(string value) =>
        value.Length > 0 && value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ',' or '/' or ':' or '@')
            ? value
            : "'" + value.Replace("'", "'\\''") + "'";
}
