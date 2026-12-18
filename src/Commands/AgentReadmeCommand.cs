using System.Text;
using DataForSeo.Console.Catalog;
using DataForSeo.Console.Infrastructure;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Commands;

/// <summary>
/// The manual an agent reads before its first call. Markdown by default so it can be pasted into
/// a system prompt or a CLAUDE.md; <c>--json</c> gives the same rules as data. The API section is
/// generated from the catalog, so it cannot fall behind the commands.
/// </summary>
public sealed class AgentReadmeCommand : Command<AgentReadmeCommand.Settings>
{
    public sealed class Settings : LocalSettings;

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        settings.ApplyOutputMode();

        if (settings.Json)
        {
            Output.WriteObject(Structured());
            return 0;
        }

        System.Console.Out.WriteLine(Readme + "\n\n" + ApiSection());
        return 0;
    }

    private static readonly List<string> Rules =
    [
        "Always pass --account. There is no default account and no environment variable.",
        "Run 'dataforseo accounts list' first if you do not know which accounts exist; ask the human which one to use.",
        "Calls that run tasks cost money on the account. Prefer the cheapest endpoint that answers the question, and never loop over keywords one call at a time when the endpoint takes a list.",
        "Find the command with 'dataforseo endpoints --search <words>', then read its fields with 'dataforseo describe <command>' before the first call.",
        "--set field=value is typed from the schema (numbers, true/false, a,b,c for arrays); --set field:=json sends raw JSON.",
        "Use --dry-run to see the request without sending it, and --result to print only tasks[].result.",
        "Sandbox accounts return dummy data. Never report sandbox numbers as real.",
        "On code auth_required or payment_required, stop and surface the remediation string. Do not retry.",
        "On code pending, the task is not finished: wait and call task-get again.",
        "Use 'dataforseo api get|post <path>' for anything the catalog does not have.",
        "Use --json when you are going to parse the output."
    ];

    private static Dictionary<string, object?> Structured() => new()
    {
        ["tool"] = "dataforseo",
        ["rules"] = Rules,
        ["apis"] = EndpointCatalog.Root.Children.Values.Select(n => new Dictionary<string, object?>
        {
            ["command"] = "dataforseo " + n.Name,
            ["description"] = EndpointCatalog.Apis.GetValueOrDefault(n.Segment),
            ["endpoints"] = n.AllLeaves().Sum(l => l.Variants.Count)
        }).ToList(),
        ["catalog"] = new Dictionary<string, object?>
        {
            ["endpoints"] = EndpointCatalog.All.Count,
            ["generatedAt"] = EndpointCatalog.GeneratedAt,
            ["source"] = EndpointCatalog.Source
        },
        ["exitCodes"] = new Dictionary<string, object?>
        {
            ["0"] = "ok",
            ["1"] = "error - unclassified, report and stop",
            ["2"] = "network - retry once, then stop",
            ["3"] = "auth_required - stop, surface the remediation to a human",
            ["4"] = "not_found - do not retry (also: no search results, task not found or expired)",
            ["5"] = "rate_limited - back off before retrying",
            ["6"] = "invalid_input - fix the call",
            ["7"] = "no_account - run dataforseo accounts list",
            ["8"] = "payment_required - stop; the balance or cost limit needs a human",
            ["9"] = "pending - the task is not finished; call task-get again later"
        }
    };

    private static string ApiSection()
    {
        var sb = new StringBuilder();
        sb.AppendLine("## The APIs");
        sb.AppendLine();
        sb.AppendLine($"{EndpointCatalog.All.Count} endpoints, from DataForSEO's OpenAPI spec of {EndpointCatalog.GeneratedAt}.");
        sb.AppendLine();
        sb.AppendLine("| Command | Endpoints | What it covers |");
        sb.AppendLine("| --- | --- | --- |");
        foreach (var node in EndpointCatalog.Root.Children.Values)
            sb.AppendLine($"| `dataforseo {node.Name}` | {node.AllLeaves().Sum(l => l.Variants.Count)} | {EndpointCatalog.Apis.GetValueOrDefault(node.Segment)} |");
        return sb.ToString().TrimEnd();
    }

    public const string Readme = """
        # dataforseo - agent operating manual

        A CLI over the DataForSEO v3 API: SERPs, keyword data, DataForSEO Labs, backlinks, on-page
        audits, domain analytics, content analysis, merchants, apps, businesses and AI optimization.
        Every endpoint in DataForSEO's OpenAPI spec is a command. Results are YAML on stdout, errors
        are YAML on stderr, and `--json` switches both to JSON. Prompts and warnings go to stderr,
        so stdout is always safe to parse.

        ## Commands mirror the URL

        The command is the API path with `/` as spaces and `_` as `-`; the snake_case spelling also
        works. Ids and country codes are positional:

            POST /v3/serp/google/organic/live/advanced     dataforseo serp google organic live advanced
            GET  /v3/serp/google/organic/task_get/advanced/{id}
                                                           dataforseo serp google organic task-get advanced <ID>
            GET  /v3/serp/google/locations/{country}       dataforseo serp google locations [COUNTRY]
            POST /v3/on_page/content_parsing               dataforseo on-page content-parsing run

        `dataforseo-labs` is also `labs`. The one oddity is the last line: a path that is also the
        prefix of other paths gets a `run` subcommand.

        Find and read an endpoint before calling it. Both are local and free:

            dataforseo endpoints --search "ranked keywords"     # search all endpoints
            dataforseo endpoints backlinks                      # everything under one API
            dataforseo describe labs google ranked-keywords live
            dataforseo describe serp/google/organic/live/advanced --brief

        `describe` lists every field with its type, whether it is required, DataForSEO's own
        description (allowed values, defaults, limits, what it costs), a docs link and a
        ready-to-run example command.

        ## Always name the account

        `--account` (short `-a`) is required on every command that calls the API. There is no
        default and no environment variable. Every call is billed to the account it runs as, and a
        sandbox account answers with dummy data; a convenience default is how an agent bills the
        wrong client or reports fake numbers.

            dataforseo accounts list                   # what is configured here
            dataforseo accounts test <name>            # who it is, and the balance
            dataforseo accounts add <name> --login <email> [--password <api-password>] [--sandbox]
            dataforseo accounts remove <name> --yes

        If you do not know which account to use, run `dataforseo accounts list` and ask the human.
        The password is the API password from https://app.dataforseo.com/api-access, not the
        dashboard password. `add` checks it with a free call before storing it.

        ## Calling an endpoint

            dataforseo serp google organic live advanced -a <account> \
                --set keyword="coffee beans" --set location_code=2840 --set language_code=en
            dataforseo labs google keyword-ideas live -a <account> \
                --set keywords=coffee,espresso --set location_name="United States" --result
            dataforseo backlinks summary live -a <account> --set target=example.com
            dataforseo keywords-data google-ads search-volume live -a <account> --data @tasks.json

        POST bodies are an array of tasks. `--data` is one task object or an array of up to 100
        (inline JSON, `@file.json`, or `-` for stdin); `--set` sets a field on every task. `--set`
        is typed from the endpoint's schema: `location_code=2840` is a number, `calculate_rectangles=true` a
        boolean, and `keywords=a,b,c` an array (use `--set keywords:='["a,b"]'` when an item has a
        comma). `--set field:=json` always sends raw JSON. Unknown field names and missing
        required fields are refused before anything is sent. In PowerShell, prefer
        `--data @file.json` over inline JSON.

        `--dry-run` prints the request instead of sending it. `--result` prints only the merged
        `tasks[].result` lists instead of the whole response envelope.

        ## Live or queued

        Most APIs have `live` endpoints that answer in the same call. Many SERP, Keywords Data,
        Merchant, App Data and Business Data endpoints also have a queue, which is cheaper:

            dataforseo serp google organic task-post -a <account> --set keyword=coffee --set location_code=2840
            dataforseo serp google organic tasks-ready -a <account>          # ids that are done
            dataforseo serp google organic task-get advanced <ID> -a <account>

        `task-post` answers with status 20100 and the task id. `task-get` on an unfinished task
        exits with code `pending` (9): wait and ask again. Results stay available for 30 days.

        ## Money

        Calls that run tasks (`live`, `task-post`, and the Labs, Backlinks, OnPage and other POST
        endpoints) are billed per task; the response's `cost` field says what each call cost.
        `tasks-ready`, `task-get`, `locations`, `languages` and `appendix user-data` are free.
        Some fields raise the price (a `depth` above 10, `max_crawl_pages`,
        `load_async_ai_overview`, `people_also_ask_click_depth`, `resolve_poisoned_results`);
        `describe` quotes DataForSEO's note on each. Check the balance with
        `dataforseo appendix user-data -a <account>` or `dataforseo accounts test <name>`.
        Do not fan out hundreds of calls without the human's go-ahead.

        ## Anything else

            dataforseo api get appendix/status -a <account>
            dataforseo api post serp/google/organic/live/advanced -a <account> --data '[{"keyword":"x","location_code":2840}]'

        `api` reaches any v3 path, including ones newer than the bundled catalog, with the same
        account handling, retries and error envelope. A single object in `--data` is wrapped in
        an array.

        ## Errors

        DataForSEO puts the outcome in `status_code` (on the request and on each task), usually
        inside an HTTP 200. The CLI turns a failure into a YAML (or JSON) envelope on stderr with a
        stable `code`, and exits with the matching status. DataForSEO's own message and status
        code are in `error` and `detail`:

            0  ok
            1  error             unclassified - report it and stop
            2  network           retry once, then stop (also DataForSEO 5xxxx and search engine errors)
            3  auth_required     stop; give the human the `remediation` string verbatim
            4  not_found         do not retry (also "no search results", task not found or expired)
            5  rate_limited      back off before trying again (the CLI already retried 4 times)
            6  invalid_input     fix the call (DataForSEO field errors land here too)
            7  no_account        run `dataforseo accounts list`
            8  payment_required  stop; the balance or the cost limit needs a human
            9  pending           the task is queued or running; call task-get again later

        When some tasks in a call fail and others succeed, the call succeeds, the failures are
        listed on stderr as warnings, and the output has every task's own `status_code`.
        """;
}
