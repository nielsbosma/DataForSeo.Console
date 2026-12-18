using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DataForSeo.Console.Catalog;

namespace DataForSeo.Console.Infrastructure;

/// <summary>
/// Builds the body of a POST: always a JSON array of task objects, which is what every DataForSEO
/// POST endpoint takes (up to 100 tasks per call, though many endpoints accept only one).
///
/// <c>--data</c> is one task object or an array of them: inline JSON, <c>@path</c> for a file, or
/// <c>-</c> for stdin. <c>--set field=value</c> then sets a field on every task. The value is typed
/// from the endpoint's schema, so <c>--set location_code=2840</c> sends a number and
/// <c>--set keywords=seo,sem</c> sends an array; <c>--set field:=json</c> sends raw JSON whatever
/// the schema says.
/// </summary>
public static class TaskBody
{
    public const int MaxTasks = 100;

    public static JsonArray Build(string? data, string[]? sets, Endpoint? endpoint, string commandLine)
    {
        var tasks = Tasks(Parse(data));

        foreach (var set in sets ?? [])
        {
            var (name, value, raw) = Split(set);
            var field = endpoint?.FindField(name);

            if (field is null && endpoint is { Fields.Length: > 0 } && !raw)
                throw DataForSeoException.Invalid(
                    $"'{name}' is not a field of {endpoint.Path}." + Suggest(name, endpoint),
                    $"See the fields: dataforseo describe {commandLine["dataforseo ".Length..]} (or use --set {name}:=<json> to send it anyway)");

            var node = raw ? ParseJson($"--set {name}:=", value) : Coerce(field, name, value);
            foreach (var task in tasks)
                task[field?.Name ?? name] = node?.DeepClone();
        }

        if (tasks.Count > MaxTasks)
            throw DataForSeoException.Invalid($"{tasks.Count} tasks in one call; DataForSEO takes at most {MaxTasks}.",
                "Split --data into batches of 100.");

        if (endpoint is not null)
        {
            foreach (var field in endpoint.RequiredFields)
            {
                var missing = tasks.Count(t => t[field.Name] is null);
                if (missing > 0)
                    throw DataForSeoException.Invalid(
                        $"Missing required field '{field.Name}'" + (field.Summary.Equals(field.Name, StringComparison.OrdinalIgnoreCase) ? "" : $" ({field.Summary})") + (tasks.Count > 1 ? $" in {missing} of {tasks.Count} tasks." : "."),
                        $"Add --set {field.Name}=<value>; all fields: dataforseo describe {commandLine["dataforseo ".Length..]}");
            }
        }

        return new JsonArray(tasks.Cast<JsonNode?>().ToArray());
    }

    /// <summary>A body for the <c>api</c> passthrough: as given, but a single object is wrapped in an array.</summary>
    public static string? Raw(string? data)
    {
        var parsed = Parse(data);
        return parsed switch
        {
            null => null,
            JsonObject obj => new JsonArray(obj.DeepClone()).ToJsonString(),
            _ => parsed.ToJsonString()
        };
    }

    private static List<JsonObject> Tasks(JsonNode? parsed) => parsed switch
    {
        null => [new JsonObject()],
        JsonObject obj => [(JsonObject)obj.DeepClone()],
        JsonArray arr when arr.All(n => n is JsonObject) && arr.Count > 0 =>
            arr.Select(n => (JsonObject)n!.DeepClone()).ToList(),
        JsonArray { Count: 0 } => [new JsonObject()],
        _ => throw DataForSeoException.Invalid("--data must be a JSON object (one task) or an array of objects (several tasks).")
    };

    private static (string Name, string Value, bool Raw) Split(string set)
    {
        var eq = set.IndexOf('=');
        if (eq <= 0)
            throw DataForSeoException.Invalid($"--set expects field=value or field:=json, got '{set}'.");

        var raw = set[eq - 1] == ':';
        var name = set[..(raw ? eq - 1 : eq)].Trim();
        if (name.Length == 0)
            throw DataForSeoException.Invalid($"--set expects field=value or field:=json, got '{set}'.");
        return (name, set[(eq + 1)..], raw);
    }

    private static JsonNode? Coerce(Field? field, string name, string value)
    {
        var type = field?.Type ?? "string";
        var trimmed = value.Trim();

        switch (type)
        {
            case "integer":
                if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return JsonValue.Create(l);
                throw DataForSeoException.Invalid($"--set {name} needs a whole number, got '{value}'.");

            case "number":
                if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return JsonValue.Create(d);
                throw DataForSeoException.Invalid($"--set {name} needs a number, got '{value}'.");

            case "boolean":
                return trimmed.ToLowerInvariant() switch
                {
                    "true" or "1" or "yes" => JsonValue.Create(true),
                    "false" or "0" or "no" => JsonValue.Create(false),
                    _ => throw DataForSeoException.Invalid($"--set {name} needs true or false, got '{value}'.")
                };

            case "array":
                if (trimmed.StartsWith('[')) return ParseJson($"--set {name}=", trimmed);
                // Comma-separated shorthand. A value that itself contains a comma needs the JSON form.
                return new JsonArray(trimmed.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Select(item => field?.Items is "integer" or "number"
                        ? Coerce(field with { Type = field.Items! }, name, item)
                        : JsonValue.Create(item))
                    .ToArray());

            case "object":
                return ParseJson($"--set {name}=", trimmed);

            default:
                return JsonValue.Create(value);
        }
    }

    private static JsonNode? Parse(string? data)
    {
        if (string.IsNullOrWhiteSpace(data)) return null;

        var text = data switch
        {
            "-" => System.Console.In.ReadToEnd(),
            _ when data.StartsWith('@') => File.ReadAllText(data[1..]),
            _ => data
        };
        return ParseJson("--data", text);
    }

    private static JsonNode? ParseJson(string what, string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException ex)
        {
            throw DataForSeoException.Invalid($"{what} is not valid JSON: {ex.Message}",
                "In PowerShell, put JSON in a file and pass --data @file.json to avoid quoting problems.");
        }
    }

    private static string Suggest(string name, Endpoint endpoint)
    {
        var close = endpoint.AllFields
            .Select(f => (f.Name, Distance: Levenshtein(name.ToLowerInvariant(), f.Name.ToLowerInvariant())))
            .Where(x => x.Distance <= Math.Max(2, name.Length / 3))
            .OrderBy(x => x.Distance)
            .Take(3)
            .Select(x => x.Name)
            .ToList();
        return close.Count == 0 ? "" : $" Did you mean {string.Join(" or ", close)}?";
    }

    private static int Levenshtein(string a, string b)
    {
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var cur = new int[b.Length + 1];
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            prev = cur;
        }
        return prev[b.Length];
    }
}
