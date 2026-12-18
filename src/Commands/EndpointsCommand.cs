using System.ComponentModel;
using DataForSeo.Console.Catalog;
using DataForSeo.Console.Infrastructure;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Commands;

/// <summary>Lists and searches the bundled endpoint catalog. Local only: no account, no cost.</summary>
public sealed class EndpointsCommand : Command<EndpointsCommand.Settings>
{
    public sealed class Settings : LocalSettings
    {
        [CommandArgument(0, "[PREFIX]")]
        [Description("Only endpoints under this command or path, e.g. 'serp google' or backlinks")]
        public string[] Prefix { get; init; } = [];

        [CommandOption("--search <TEXT>")]
        [Description("Only endpoints whose path, summary or description contains all these words")]
        public string? Search { get; init; }

        [CommandOption("--method <METHOD>")]
        [Description("Only GET or only POST endpoints")]
        public string? Method { get; init; }
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        settings.ApplyOutputMode();

        IEnumerable<EndpointLeaf> leaves = EndpointCatalog.Root.AllLeaves();
        if (settings.Prefix.Length > 0)
        {
            var node = EndpointCatalog.Find(settings.Prefix)
                ?? throw DataForSeoException.NotFound($"No endpoints under '{string.Join(" ", settings.Prefix)}'.");
            leaves = node.AllLeaves();
        }

        if (!string.IsNullOrWhiteSpace(settings.Method))
            leaves = leaves.Where(l => l.Variants.Any(v => v.Method.Equals(settings.Method, StringComparison.OrdinalIgnoreCase)));

        if (!string.IsNullOrWhiteSpace(settings.Search))
        {
            var words = settings.Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            leaves = leaves.Where(l =>
            {
                var text = string.Join(" ", l.Variants.Select(v => $"{v.Path} {v.Summary} {v.Description}")) + " " + string.Join(" ", l.Words);
                return words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
            });
        }

        var list = leaves.Select(Entry).ToList();
        Output.WriteObject(new Dictionary<string, object?>
        {
            ["endpoints"] = list,
            ["count"] = list.Count,
            ["catalog"] = $"{EndpointCatalog.All.Count} endpoints, generated {EndpointCatalog.GeneratedAt}"
        });
        return 0;
    }

    public static Dictionary<string, object?> Entry(EndpointLeaf leaf) => new()
    {
        ["command"] = Usage(leaf),
        ["method"] = leaf.Primary.Method,
        ["path"] = leaf.Primary.Path,
        ["summary"] = leaf.Primary.Summary
    };

    public static string Usage(EndpointLeaf leaf) => leaf.CommandLine + leaf.Kind switch
    {
        ArgKind.Id => " <ID>",
        ArgKind.OptionalCountry => " [COUNTRY]",
        ArgKind.Country => " <COUNTRY>",
        ArgKind.ShopAdAclk => " <SHOP_AD_ACLK>",
        _ => ""
    };
}
