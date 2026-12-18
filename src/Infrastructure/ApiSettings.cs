using System.ComponentModel;
using DataForSeo.Console.Auth;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Infrastructure;

/// <summary>Settings for every command, including the ones that never call the API.</summary>
public class LocalSettings : CommandSettings
{
    [CommandOption("--json")]
    [Description("Print raw JSON instead of YAML, for scripting")]
    public bool Json { get; init; }

    /// <summary>
    /// Commands render through <see cref="Output"/> without knowing their settings, so the
    /// choice is recorded once, here, before anything is written.
    /// </summary>
    public void ApplyOutputMode() => Output.UseJson = Json;
}

/// <summary>Settings for a command that talks to the DataForSEO API as one configured account.</summary>
public class ApiSettings : LocalSettings
{
    /// <summary>
    /// Required, but not declared <c>required</c> - a missing value is resolved by
    /// <see cref="AccountResolver"/> so the failure carries the list of configured accounts
    /// instead of Spectre's bare parse error.
    /// </summary>
    [CommandOption("-a|--account <ACCOUNT>")]
    [Description("Account to run against (required; see 'dataforseo accounts list')")]
    public string? Account { get; init; }

    [CommandOption("--timeout <SECONDS>")]
    [Description("Give up on a request after this many seconds (default 300; live endpoints can be slow)")]
    public int Timeout { get; init; } = 300;

    public DataForSeoClient CreateClient()
    {
        ApplyOutputMode();

        var account = AccountResolver.Resolve(Account);
        return new DataForSeoClient(account.Credentials, TimeSpan.FromSeconds(Math.Max(1, Timeout)));
    }
}
