#:package YamlDotNet@18.1.0
#:property PublishAot=false

// Regenerates src/Catalog/endpoints.json from DataForSEO's official OpenAPI specification
// (https://github.com/dataforseo/OpenApiDocumentation). Run from the repo root:
//
//   dotnet run tools/GenerateCatalog.cs
//   dotnet run tools/GenerateCatalog.cs -- path/to/openapi_specification.yaml
//
// The CLI builds its whole command tree from this file, so a new DataForSEO endpoint is one
// regeneration away. Commit the result together with the README table if endpoints changed.

using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

const string SpecUrl =
    "https://raw.githubusercontent.com/dataforseo/OpenApiDocumentation/master/openapi_specification.yaml";

var source = args.FirstOrDefault(a => !a.StartsWith("--")) ?? SpecUrl;
var root = FindRepoRoot();
var output = Path.Combine(root, "src", "Catalog", "endpoints.json");

Console.Error.WriteLine($"Reading {source}");
string yamlText;
if (source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
{
    using var http = new HttpClient();
    http.DefaultRequestHeaders.UserAgent.ParseAdd("DataForSeo.Console-catalog-generator");
    yamlText = await http.GetStringAsync(source);
}
else
{
    yamlText = await File.ReadAllTextAsync(source);
}

var stream = new YamlStream();
stream.Load(new StringReader(yamlText));
var doc = (YamlMappingNode)stream.Documents[0].RootNode;
var schemas = Map(Map(doc, "components"), "schemas");
var paths = Map(doc, "paths");

var endpoints = new JsonArray();
var count = 0;

foreach (var (pathKey, pathValue) in paths!.Children)
{
    var fullPath = Scalar(pathKey)!;
    if (!fullPath.StartsWith("/v3/")) continue;
    var path = fullPath["/v3/".Length..];

    foreach (var (methodKey, opNode) in ((YamlMappingNode)pathValue).Children)
    {
        var method = Scalar(methodKey)!.ToUpperInvariant();
        var op = (YamlMappingNode)opNode;
        var description = Text(Str(op, "description"));
        var tags = Seq(op, "tags")?.Children.Select(Scalar).ToList() ?? [];

        var endpoint = new JsonObject
        {
            ["path"] = path,
            ["method"] = method,
            ["group"] = tags.FirstOrDefault(),
            ["operationId"] = Str(op, "operationId"),
            ["summary"] = Summary(description, path, method),
            ["description"] = description
        };

        var pathParams = new JsonArray();
        var queryParams = new JsonArray();
        foreach (var p in Seq(op, "parameters")?.Children.OfType<YamlMappingNode>() ?? [])
        {
            var param = new JsonObject
            {
                ["name"] = Str(p, "name"),
                ["type"] = Str(Map(p, "schema"), "type") ?? "string",
                ["description"] = Text(Str(p, "description"))
            };
            var example = Str(p, "example");
            if (example is not null) param["example"] = example;
            if (Str(p, "in") == "path") pathParams.Add(param);
            else queryParams.Add(param);
        }
        if (pathParams.Count > 0) endpoint["pathParams"] = pathParams;
        if (queryParams.Count > 0) endpoint["queryParams"] = queryParams;

        var bodySchema = Map(Map(Map(Map(op, "requestBody"), "content"), "application/json"), "schema");
        if (bodySchema is not null)
        {
            var items = Map(bodySchema, "items");
            var reference = Seq(items, "oneOf")?.Children.OfType<YamlMappingNode>()
                .Select(n => Str(n, "$ref")).FirstOrDefault(r => r is not null)
                ?? Str(items, "$ref");
            var schema = reference is null ? items : Map(schemas, reference.Split('/')[^1]);

            var fields = new JsonArray();
            foreach (var (nameNode, propNode) in Map(schema, "properties")?.Children ?? Enumerable.Empty<KeyValuePair<YamlNode, YamlNode>>())
            {
                var prop = (YamlMappingNode)propNode;
                var text = Text(Str(prop, "description"));
                var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var field = new JsonObject
                {
                    ["name"] = Scalar(nameNode),
                    ["type"] = Str(prop, "type") ?? "object"
                };
                var itemType = Str(Map(prop, "items"), "type");
                if (itemType is not null) field["items"] = itemType;
                field["required"] = Requirement(lines);
                field["summary"] = lines.FirstOrDefault() ?? "";
                field["description"] = string.Join("\n", lines.Skip(1));
                fields.Add(field);
            }
            endpoint["fields"] = fields;

            var example = Node(bodySchema.Children.TryGetValue(new YamlScalarNode("example"), out var ex) ? ex : null);
            if (example is not null) endpoint["example"] = example;
        }

        endpoints.Add(endpoint);
        count++;
    }
}

// Docs pages mostly sit at the API path (docs.dataforseo.com/v3/<path without ids>/), but not
// always, so each link is kept only if the page answers 200. Pass --no-docs to skip the check.
if (!args.Contains("--no-docs"))
{
    using var docsHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    docsHttp.DefaultRequestHeaders.UserAgent.ParseAdd("DataForSeo.Console-catalog-generator");
    var checkedUrls = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
    var all = endpoints.OfType<JsonObject>().ToList();
    var found = 0;
    await Parallel.ForEachAsync(all, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (endpoint, ct) =>
    {
        var docPath = string.Join("/", endpoint["path"]!.GetValue<string>().Split('/').Where(s => !s.StartsWith('{')));
        var url = $"https://docs.dataforseo.com/v3/{docPath}/";
        if (!checkedUrls.TryGetValue(url, out var ok))
        {
            try
            {
                using var response = await docsHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                ok = response.IsSuccessStatusCode;
            }
            catch (Exception)
            {
                ok = false;
            }
            checkedUrls[url] = ok;
        }
        if (ok)
        {
            lock (endpoint) endpoint["docs"] = url;
            Interlocked.Increment(ref found);
        }
    });
    Console.Error.WriteLine($"Docs links: {found} of {all.Count} endpoints have a page at the API path.");
}

var catalog = new JsonObject
{
    ["source"] = SpecUrl,
    ["generatedAt"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd"),
    ["count"] = count,
    ["endpoints"] = endpoints
};

Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await File.WriteAllTextAsync(output, catalog.ToJsonString(new JsonSerializerOptions
{
    WriteIndented = true,
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
}) + "\n", new UTF8Encoding(false));

Console.Error.WriteLine($"Wrote {count} endpoints to {output}");
return 0;

// ---------------------------------------------------------------------------------------------

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "DataForSeo.Console.csproj")))
        dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Run this from inside the DataForSeo.Console repo.");
}

static YamlMappingNode? Map(YamlNode? node, string key) =>
    node is YamlMappingNode m && m.Children.TryGetValue(new YamlScalarNode(key), out var v) ? v as YamlMappingNode : null;

static YamlSequenceNode? Seq(YamlNode? node, string key) =>
    node is YamlMappingNode m && m.Children.TryGetValue(new YamlScalarNode(key), out var v) ? v as YamlSequenceNode : null;

static string? Str(YamlNode? node, string key) =>
    node is YamlMappingNode m && m.Children.TryGetValue(new YamlScalarNode(key), out var v) ? Scalar(v) : null;

static string? Scalar(YamlNode? node) => (node as YamlScalarNode)?.Value;

/// <summary>A YAML example as JSON, guessing scalar types the way a YAML 1.2 core schema reader would.</summary>
static JsonNode? Node(YamlNode? node) => node switch
{
    YamlMappingNode m => new JsonObject(m.Children.Select(kv =>
        KeyValuePair.Create(Scalar(kv.Key) ?? "", Node(kv.Value)))),
    YamlSequenceNode s => new JsonArray(s.Children.Select(Node).ToArray()),
    YamlScalarNode { Style: YamlDotNet.Core.ScalarStyle.Plain } sc => PlainScalar(sc.Value),
    YamlScalarNode sc => JsonValue.Create(sc.Value),
    _ => null
};

static JsonNode? PlainScalar(string? value)
{
    if (value is null or "~" or "null") return null;
    if (value is "true" or "false") return JsonValue.Create(value == "true");
    if (long.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var l))
        return JsonValue.Create(l);
    if (Regex.IsMatch(value, @"^-?\d+\.\d+$") &&
        double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var d))
        return JsonValue.Create(d);
    return JsonValue.Create(value);
}

/// <summary>DataForSEO writes its docs as HTML fragments; the CLI prints plain text.</summary>
static string Text(string? html)
{
    if (string.IsNullOrWhiteSpace(html)) return "";
    var t = Regex.Replace(html, @"<\s*(br|p|/p|li|/li|ul|/ul|ol|/ol|div|/div|h\d|/h\d)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
    t = Regex.Replace(t, @"<a\s[^>]*href=""([^""]+)""[^>]*>(.*?)</a>", m =>
        m.Groups[1].Value.StartsWith("http") && !m.Groups[2].Value.Contains(m.Groups[1].Value)
            ? $"{m.Groups[2].Value} ({m.Groups[1].Value})"
            : m.Groups[2].Value, RegexOptions.IgnoreCase | RegexOptions.Singleline);
    t = Regex.Replace(t, "<[^>]+>", "");
    t = WebUtility.HtmlDecode(t).Replace(' ', ' ').Replace("‌", "").Replace("​", "");
    t = Regex.Replace(t, @"[ \t\r]+", " ");
    t = Regex.Replace(t, @" *\n *", "\n");
    t = Regex.Replace(t, @"\n{2,}", "\n");
    return t.Trim();
}

/// <summary>
/// The spec marks nothing as required; DataForSEO says it in each field's prose instead
/// ("required field", "required field if you don't specify location_name", "optional field").
/// </summary>
static string Requirement(string[] lines)
{
    var line = lines.Skip(1).FirstOrDefault(l => l.StartsWith("required", StringComparison.OrdinalIgnoreCase) ||
                                                 l.StartsWith("optional", StringComparison.OrdinalIgnoreCase))
               ?? lines.FirstOrDefault(l => l.Contains("required field", StringComparison.OrdinalIgnoreCase))
               ?? "";
    if (line.StartsWith("optional", StringComparison.OrdinalIgnoreCase)) return "no";
    if (!line.Contains("required", StringComparison.OrdinalIgnoreCase)) return "no";
    return Regex.IsMatch(line, @"^required( field)?\s*$", RegexOptions.IgnoreCase) ? "yes" : "conditional";
}

/// <summary>One line for --help: the description's first sentence, or a label built from the path.</summary>
static string Summary(string description, string path, string method)
{
    var first = description.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .FirstOrDefault() ?? "";
    var sentence = Regex.Match(first, @"^.+?[.!?](?=\s|$)").Value;
    if (sentence.Length == 0) sentence = first;

    var generic = sentence.Length < 12 ||
                  sentence.StartsWith("Description of the fields", StringComparison.OrdinalIgnoreCase) ||
                  sentence.StartsWith("Note that", StringComparison.OrdinalIgnoreCase);
    if (!generic) return sentence;

    var segments = path.Split('/').Where(s => !s.StartsWith('{')).ToList();
    var at = segments.FindLastIndex(s => s is "task_get" or "task_post" or "live" or "tasks_ready" or "tasks_fixed");
    var format = at >= 0 && at < segments.Count - 1 ? $" ({segments[at + 1]})" : "";
    return (at < 0 ? "" : segments[at]) switch
    {
        "task_get" => "Get the results of a finished task by its id" + format + ".",
        "task_post" => "Queue tasks; collect them later with tasks_ready and task_get.",
        "live" => "Run the request live and get the results in the response" + format + ".",
        "tasks_ready" => "List finished tasks that have not been collected yet.",
        "tasks_fixed" => "List tasks that were re-parsed after a fix.",
        _ when segments[^1] == "locations" => "List the locations this API supports (optionally for one country).",
        _ when segments[^1] == "languages" => "List the languages this API supports.",
        _ => $"{method} {string.Join("/", segments)}"
    };
}
