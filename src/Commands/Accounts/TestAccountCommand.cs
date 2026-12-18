using System.ComponentModel;
using DataForSeo.Console.Auth;
using DataForSeo.Console.Infrastructure;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Commands.Accounts;

public sealed class TestAccountCommand : AsyncCommand<TestAccountCommand.Settings>
{
    public sealed class Settings : LocalSettings
    {
        [CommandArgument(0, "<NAME>")]
        [Description("Account name")]
        public string Name { get; init; } = "";
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        settings.ApplyOutputMode();

        var account = AccountResolver.Resolve(settings.Name);
        var client = new DataForSeoClient(account.Credentials, TimeSpan.FromSeconds(60));
        var (user, doc) = await UserData.FetchAsync(client);
        using var _ = doc;

        var result = new Dictionary<string, object?>
        {
            ["name"] = account.Name,
            ["login"] = user.Login,
            ["sandbox"] = account.Config.Sandbox,
            ["status"] = "valid",
            ["balance"] = user.Balance,
            ["currency"] = user.Currency,
            ["user"] = Json.ToObject(user.Raw)
        };

        // Drift means the stored password now belongs to a different login, so every call made
        // with this account name is billed to someone else.
        if (!string.IsNullOrWhiteSpace(account.Config.Identity) && user.Login.Length > 0 &&
            !user.Login.Equals(account.Config.Identity, StringComparison.OrdinalIgnoreCase))
            result["warning"] = $"This account was added as {account.Config.Identity}, but its credentials now report {user.Login}.";

        Output.WriteObject(result);
        return 0;
    }
}
