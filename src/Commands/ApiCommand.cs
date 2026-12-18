using System.ComponentModel;
using DataForSeo.Console.Catalog;
using DataForSeo.Console.Commands.Endpoints;
using DataForSeo.Console.Infrastructure;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Commands;

/// <summary>
/// The escape hatch: any v3 path, including one that is newer than the bundled catalog, with the
/// same account handling, retries and error envelope as the generated commands.
/// </summary>
public sealed class ApiCommand : AsyncCommand<ApiCommand.Settings>
{
    public sealed class Settings : ApiSettings
    {
        [CommandArgument(0, "<PATH>")]
        [Description("Path under https://api.dataforseo.com/v3/, e.g. 'serp/google/organic/live/advanced' (a full URL works too)")]
        public string Path { get; init; } = "";

        [CommandOption("-d|--data <JSON>")]
        [Description("Request body: inline JSON, @file.json, or - for stdin; a single object is wrapped in an array")]
        public string? Data { get; init; }

        [CommandOption("-s|--set <FIELD=VALUE>")]
        [Description("Set a field on every task, repeatable (typed from the schema when the path is in the catalog)")]
        public string[]? Set { get; init; }

        [CommandOption("--query <KEY=VALUE>")]
        [Description("Query parameter, repeatable")]
        public string[]? Query { get; init; }

        [CommandOption("--result")]
        [Description("Print only the results (tasks[].result, merged into one list)")]
        public bool Result { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var method = context.Data as HttpMethod ?? HttpMethod.Get;
        var path = RequestPath.Normalize(settings.Path);

        string? body = null;
        if (method == HttpMethod.Post)
        {
            if (settings.Set is { Length: > 0 })
            {
                // Typed like the generated commands when the path is known, plain strings otherwise.
                var endpoint = EndpointCatalog.ForPath(path, "POST");
                body = TaskBody.Build(settings.Data, settings.Set, endpoint, "dataforseo api post " + path).ToJsonString();
            }
            else
            {
                body = TaskBody.Raw(settings.Data) ?? "[{}]";
            }
        }

        var client = settings.CreateClient();
        using var doc = await client.SendAsync(method, RequestPath.WithQuery(path, RequestPath.Pairs(settings.Query)), body);

        if (settings.Result)
            Output.WriteObject(EndpointCommand<GetSettings>.Results(doc));
        else
            Output.Write(doc);
        return 0;
    }
}
