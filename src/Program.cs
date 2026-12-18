using DataForSeo.Console.Catalog;
using DataForSeo.Console.Commands;
using DataForSeo.Console.Commands.Accounts;
using DataForSeo.Console.Commands.Endpoints;
using DataForSeo.Console.Infrastructure;
using Spectre.Console.Cli;

// Piped output on Windows defaults to the OEM code page, which garbles the non-ASCII keywords,
// titles and snippets that SERP data is full of. stdout, stderr and stdin (for --data -) are UTF-8.
System.Console.OutputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
System.Console.InputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

// The error envelope is rendered before any command has run, so the format has to be known
// before Spectre parses anything. Commands overwrite this with the same value.
Output.UseJson = args.Contains("--json");

var app = new CommandApp();

app.Configure(config =>
{
    config.SetApplicationName("dataforseo");
    config.SetExceptionHandler((ex, _) => ErrorOutput.Write(ex));

    config.AddBranch("accounts", accounts =>
    {
        accounts.SetDescription("Manage DataForSEO accounts (API login and password) stored in the OS keystore");
        accounts.AddCommand<AddAccountCommand>("add")
            .WithDescription("Verify an API login and store its password in the OS keystore");
        accounts.AddCommand<ListAccountsCommand>("list")
            .WithDescription("List configured accounts");
        accounts.AddCommand<TestAccountCommand>("test")
            .WithDescription("Check that an account's credentials still work, and show its balance");
        accounts.AddCommand<RemoveAccountCommand>("remove")
            .WithDescription("Remove an account and delete its stored password");
    });

    config.AddCommand<EndpointsCommand>("endpoints")
        .WithDescription($"List or search all {EndpointCatalog.All.Count} endpoints (local, no account needed)");
    config.AddCommand<DescribeCommand>("describe")
        .WithDescription("Show an endpoint's fields, types and an example command (local, no account needed)");
    config.AddCommand<AgentReadmeCommand>("agent-readme")
        .WithDescription("Print the operating manual for an LLM agent driving this CLI");

    // One branch per DataForSEO API, then one level per URL segment, generated from the catalog.
    foreach (var node in EndpointCatalog.Root.Children.Values)
    {
        var branch = config.AddBranch(node.Name, child => AddChildren(child, node));
        if (node.Segment != node.Name) branch.WithAlias(node.Segment);
        if (node.Segment == "dataforseo_labs") branch.WithAlias("labs");
    }

    config.AddBranch("api", api =>
    {
        api.SetDescription("Call any DataForSEO v3 path directly");
        api.AddCommand<ApiCommand>("get").WithData(HttpMethod.Get).WithDescription("GET a path");
        api.AddCommand<ApiCommand>("post").WithData(HttpMethod.Post).WithDescription("POST tasks to a path");
    });
});

return app.Run(args);

static void AddChildren(IConfigurator<CommandSettings> config, CommandNode node)
{
    config.SetDescription(Spectre.Console.Markup.Escape(
        EndpointCatalog.Apis.GetValueOrDefault(node.Segment)
        ?? $"{string.Join(" ", node.Words)}: {node.AllLeaves().Sum(l => l.Variants.Count)} endpoints"));

    foreach (var child in node.Children.Values)
    {
        if (child.Children.Count == 0)
        {
            AddLeaf(config, child);
            continue;
        }

        var branch = config.AddBranch(child.Name, c => AddChildren(c, child));
        if (child.Segment != child.Name) branch.WithAlias(child.Segment);
    }
}

static void AddLeaf(IConfigurator<CommandSettings> config, CommandNode node)
{
    var leaf = node.Leaf!;
    ICommandConfigurator command = (leaf.Kind, leaf.IsPost) switch
    {
        (ArgKind.None, true) => config.AddCommand<EndpointCommand<PostSettings>>(node.Name),
        (ArgKind.None, false) => config.AddCommand<EndpointCommand<GetSettings>>(node.Name),
        (ArgKind.Id, _) => config.AddCommand<EndpointCommand<IdSettings>>(node.Name),
        (ArgKind.OptionalCountry, _) => config.AddCommand<EndpointCommand<OptionalCountrySettings>>(node.Name),
        (ArgKind.Country, _) => config.AddCommand<EndpointCommand<CountrySettings>>(node.Name),
        (ArgKind.ShopAdAclk, _) => config.AddCommand<EndpointCommand<ShopAdAclkSettings>>(node.Name),
        _ => throw new InvalidOperationException($"No command shape for {leaf.Primary.Path}.")
    };

    command.WithData(leaf).WithDescription(leaf.Help);
    if (node.Segment != node.Name) command.WithAlias(node.Segment);
}
