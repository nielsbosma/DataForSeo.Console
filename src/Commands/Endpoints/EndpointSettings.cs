using System.ComponentModel;
using DataForSeo.Console.Infrastructure;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Commands.Endpoints;

/// <summary>
/// Options every generated endpoint command shares. The subclasses differ only in their
/// positional argument, which Spectre needs declared on a type: a task id, a country code, or none.
/// </summary>
public class EndpointSettings : ApiSettings
{
    [CommandOption("--result")]
    [Description("Print only the results (tasks[].result, merged into one list) instead of the whole response")]
    public bool Result { get; init; }

    [CommandOption("--dry-run")]
    [Description("Print the request that would be sent, without sending it (and without needing an account)")]
    public bool DryRun { get; init; }

    [CommandOption("--query <KEY=VALUE>")]
    [Description("Query parameter, repeatable, e.g. --query resolve_goto_urls=true")]
    public string[]? Query { get; init; }

    /// <summary>The positional value that goes into the URL path, if the command takes one.</summary>
    public virtual string? PathValue => null;
}

/// <summary>A POST endpoint: a body of tasks built from --data and --set.</summary>
public sealed class PostSettings : EndpointSettings
{
    [CommandOption("-d|--data <JSON>")]
    [Description("Task(s) as JSON: one object or an array of up to 100; inline, @file.json, or - for stdin")]
    public string? Data { get; init; }

    [CommandOption("-s|--set <FIELD=VALUE>")]
    [Description("Set a field on every task, repeatable. Typed from the schema (numbers, true/false, a,b,c for arrays); FIELD:=json sends raw JSON")]
    public string[]? Set { get; init; }
}

public sealed class GetSettings : EndpointSettings;

public sealed class IdSettings : EndpointSettings
{
    [CommandArgument(0, "<ID>")]
    [Description("Task id (a UUID, from task-post or tasks-ready)")]
    public string Id { get; init; } = "";

    public override string? PathValue => Id;
}

public sealed class OptionalCountrySettings : EndpointSettings
{
    [CommandArgument(0, "[COUNTRY]")]
    [Description("ISO country code, e.g. us or se, to list only that country's locations")]
    public string? Country { get; init; }

    public override string? PathValue => Country;
}

public sealed class CountrySettings : EndpointSettings
{
    [CommandArgument(0, "<COUNTRY>")]
    [Description("ISO country code, e.g. us or se")]
    public string Country { get; init; } = "";

    public override string? PathValue => Country;
}

public sealed class ShopAdAclkSettings : EndpointSettings
{
    [CommandArgument(0, "<SHOP_AD_ACLK>")]
    [Description("The shop_ad_aclk value from a Google Shopping sellers result")]
    public string ShopAdAclk { get; init; } = "";

    public override string? PathValue => ShopAdAclk;
}
