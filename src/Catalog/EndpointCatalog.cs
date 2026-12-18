using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataForSeo.Console.Catalog;

public sealed record Param(string Name, string Type, string Description, string? Example);

public sealed record Field(string Name, string Type, string? Items, string Required, string Summary, string Description)
{
    public bool IsRequired => Required == "yes";
}

/// <summary>One DataForSEO endpoint, as read from the OpenAPI spec by tools/GenerateCatalog.cs.</summary>
public sealed record Endpoint(
    string Path,
    string Method,
    string? Group,
    string? OperationId,
    string Summary,
    string Description,
    Param[]? PathParams,
    Param[]? QueryParams,
    Field[]? Fields,
    JsonElement? Example,
    string? Docs)
{
    public bool IsPost => Method == "POST";
    public IReadOnlyList<Field> AllFields => Fields ?? [];

    /// <summary>
    /// Fields every task must carry. The spec flattens nested fields into the same list (for
    /// llm_mentions/multi_target_metrics, <c>target</c> is required inside each <c>targets[]</c>
    /// item, not on the task), so a field only counts when the spec's own example sends it at the
    /// top level too.
    /// </summary>
    public IEnumerable<Field> RequiredFields => AllFields.Where(f =>
        f.IsRequired &&
        (Example is not { ValueKind: JsonValueKind.Array } example ||
         example.EnumerateArray().FirstOrDefault() is not { ValueKind: JsonValueKind.Object } task ||
         task.TryGetProperty(f.Name, out _)));

    public Field? FindField(string name) =>
        AllFields.FirstOrDefault(f => f.Name == name) ??
        AllFields.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>What the positional argument of a command is, decided by its endpoints' path parameters.</summary>
public enum ArgKind
{
    None,
    Id,
    OptionalCountry,
    Country,
    ShopAdAclk
}

/// <summary>
/// A runnable command. Usually one endpoint; <c>locations</c> is two (<c>.../locations</c> and
/// <c>.../locations/{country}</c>) folded into one command with an optional argument.
/// </summary>
public sealed class EndpointLeaf
{
    public required string[] Words { get; init; }
    public required List<Endpoint> Variants { get; init; }

    public Endpoint Primary => Variants.FirstOrDefault(v => v.PathParams is { Length: > 0 }) ?? Variants[0];
    public bool IsPost => Primary.IsPost;
    public string CommandLine => "dataforseo " + string.Join(" ", Words);

    public ArgKind Kind
    {
        get
        {
            var param = Primary.PathParams?.FirstOrDefault()?.Name;
            var optional = Variants.Any(v => v.PathParams is not { Length: > 0 });
            return param switch
            {
                null => ArgKind.None,
                "id" => ArgKind.Id,
                "country" => optional ? ArgKind.OptionalCountry : ArgKind.Country,
                "shop_ad_aclk" => ArgKind.ShopAdAclk,
                _ => throw new InvalidOperationException($"Unsupported path parameter '{param}' in {Primary.Path}.")
            };
        }
    }

    /// <summary>The endpoint to call: the one with a path parameter when a value was given.</summary>
    public Endpoint Pick(string? argument) =>
        string.IsNullOrWhiteSpace(argument)
            ? Variants.FirstOrDefault(v => v.PathParams is not { Length: > 0 }) ?? Primary
            : Primary;

    /// <summary>The help line: the endpoint's own summary, shortened to fit a terminal.</summary>
    public string Help
    {
        get
        {
            var text = Primary.Summary;
            if (text.Length > 140) text = text[..137].TrimEnd() + "...";
            // Spectre renders descriptions as markup, so brackets in DataForSEO's text must be escaped.
            return Spectre.Console.Markup.Escape(IsPost ? text : text + " [GET]");
        }
    }
}

/// <summary>A branch of the command tree: one URL path segment, e.g. <c>serp</c> or <c>google</c>.</summary>
public sealed class CommandNode
{
    public required string Segment { get; init; }
    public required string[] Words { get; init; }
    public string Name => EndpointCatalog.Kebab(Segment);
    public SortedDictionary<string, CommandNode> Children { get; } = new(StringComparer.Ordinal);
    public EndpointLeaf? Leaf { get; set; }

    public IEnumerable<EndpointLeaf> AllLeaves() =>
        (Leaf is null ? [] : new[] { Leaf }).Concat(Children.Values.SelectMany(c => c.AllLeaves()));
}

/// <summary>
/// Every DataForSEO v3 endpoint, from the embedded <c>endpoints.json</c>. The command tree mirrors
/// the URL: <c>serp/google/organic/task_get/advanced/{id}</c> is
/// <c>dataforseo serp google organic task-get advanced &lt;ID&gt;</c>. Segments are kebab-case, and
/// the original snake_case spelling is registered as an alias so a path copied from the docs works.
/// </summary>
public static class EndpointCatalog
{
    private sealed record CatalogFile(string Source, string GeneratedAt, int Count, Endpoint[] Endpoints);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly Lazy<CatalogFile> File = new(Load);
    private static readonly Lazy<CommandNode> Tree = new(Build);

    public static IReadOnlyList<Endpoint> All => File.Value.Endpoints;
    public static string GeneratedAt => File.Value.GeneratedAt;
    public static string Source => File.Value.Source;
    public static CommandNode Root => Tree.Value;

    /// <summary>One line per API, for the top-level help and the agent manual.</summary>
    public static readonly Dictionary<string, string> Apis = new()
    {
        ["serp"] = "SERP API: live and queued search results from Google, Bing, YouTube, Yahoo, Baidu, Naver, Seznam",
        ["keywords_data"] = "Keywords Data API: search volume and keyword ideas from Google Ads, Bing, Google Trends, clickstream",
        ["dataforseo_labs"] = "DataForSEO Labs API: keyword research, ranked keywords, competitors and traffic from DataForSEO's own database",
        ["backlinks"] = "Backlinks API: backlinks, referring domains, anchors and link metrics",
        ["on_page"] = "OnPage API: crawl a site and audit its pages, plus Lighthouse and instant page checks",
        ["domain_analytics"] = "Domain Analytics API: technologies a site uses, and WHOIS data",
        ["content_analysis"] = "Content Analysis API: citations, sentiment and trends across the web",
        ["merchant"] = "Merchant API: Google Shopping and Amazon products, sellers and ASINs",
        ["app_data"] = "App Data API: Google Play and App Store searches, app info, lists and reviews",
        ["business_data"] = "Business Data API: Google Business profiles, reviews, hotels, Trustpilot and Tripadvisor",
        ["ai_optimization"] = "AI Optimization API: LLM responses, LLM scrapers, AI keyword data and LLM mentions",
        ["appendix"] = "Appendix: account usage and balance, status, error codes, webhooks"
    };

    public static string Kebab(string segment) => segment.Replace('_', '-');

    private static CatalogFile Load()
    {
        using var stream = typeof(EndpointCatalog).Assembly.GetManifestResourceStream("endpoints.json")
            ?? throw new InvalidOperationException("The endpoint catalog is missing from the build.");
        return JsonSerializer.Deserialize<CatalogFile>(stream, Options)
            ?? throw new InvalidOperationException("The endpoint catalog is empty.");
    }

    private static CommandNode Build()
    {
        var root = new CommandNode { Segment = "", Words = [] };

        foreach (var endpoint in File.Value.Endpoints)
        {
            var segments = endpoint.Path.Split('/').Where(s => !s.StartsWith('{')).ToArray();
            var node = root;
            foreach (var segment in segments)
            {
                if (!node.Children.TryGetValue(segment, out var child))
                {
                    child = new CommandNode { Segment = segment, Words = [.. node.Words, Kebab(segment)] };
                    node.Children[segment] = child;
                }
                node = child;
            }

            if (node.Leaf is null)
                node.Leaf = new EndpointLeaf { Words = node.Words, Variants = [endpoint] };
            else
                node.Leaf.Variants.Add(endpoint);
        }

        Relocate(root);
        return root;
    }

    /// <summary>
    /// The command name for an endpoint whose path is also the prefix of other endpoints:
    /// <c>on_page/content_parsing</c> is <c>on-page content-parsing run</c>, next to
    /// <c>on-page content-parsing live</c>. (A Spectre branch can have a default command, but it
    /// then parses the options of that command unreliably.)
    /// </summary>
    public const string SelfCommand = "run";

    private static void Relocate(CommandNode node)
    {
        foreach (var child in node.Children.Values.ToList()) Relocate(child);
        if (node.Leaf is null || node.Children.Count == 0) return;

        if (node.Children.ContainsKey(SelfCommand))
            throw new InvalidOperationException($"{node.Leaf.Primary.Path} has a real '{SelfCommand}' segment; pick another name for SelfCommand.");

        string[] words = [.. node.Words, SelfCommand];
        node.Children[SelfCommand] = new CommandNode
        {
            Segment = SelfCommand,
            Words = words,
            Leaf = new EndpointLeaf { Words = words, Variants = node.Leaf.Variants }
        };
        node.Leaf = null;
    }

    /// <summary>
    /// Finds the node named by command words (<c>serp google organic live advanced</c>), an API
    /// path (<c>serp/google/organic/live/advanced</c>, with or without <c>/v3/</c> or the host),
    /// or a mix. Words past a leaf are taken as its path parameter and ignored.
    /// </summary>
    public static CommandNode? Find(IEnumerable<string> words)
    {
        var segments = words
            .SelectMany(w => Strip(w).Split(['/', ' '], StringSplitOptions.RemoveEmptyEntries))
            .Select(s => s.Replace('-', '_'))
            .ToList();
        if (segments.Count > 0 && segments[0] == "dataforseo") segments.RemoveAt(0);

        var node = Root;
        foreach (var segment in segments)
        {
            var next = node.Children.GetValueOrDefault(segment) ??
                       node.Children.Values.FirstOrDefault(c => c.Segment.Equals(segment, StringComparison.OrdinalIgnoreCase));
            if (next is null) return node.Leaf is not null && node != Root ? node : null;
            node = next;
        }
        return node == Root ? null : node;
    }

    /// <summary>The catalog entry for a request path, if there is one (used by <c>api post</c> for typing <c>--set</c>).</summary>
    public static Endpoint? ForPath(string path, string method)
    {
        var node = Find([path]);
        var leaf = node?.Leaf ?? node?.Children.GetValueOrDefault(SelfCommand)?.Leaf;
        return leaf?.Variants.FirstOrDefault(v => v.Method == method);
    }

    private static string Strip(string word)
    {
        var w = word.Trim();
        foreach (var prefix in new[] { "https://api.dataforseo.com", "https://sandbox.dataforseo.com", "https://docs.dataforseo.com" })
            if (w.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) w = w[prefix.Length..];
        w = w.Split('?')[0].Trim('/');
        if (w.StartsWith("v3/", StringComparison.OrdinalIgnoreCase)) w = w[3..];
        return w;
    }
}
