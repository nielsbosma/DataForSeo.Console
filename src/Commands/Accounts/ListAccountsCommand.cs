using System.ComponentModel;
using DataForSeo.Console.Auth;
using DataForSeo.Console.Infrastructure;
using DataForSeo.Console.Storage;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Commands.Accounts;

public sealed class ListAccountsCommand : AsyncCommand<ListAccountsCommand.Settings>
{
    public sealed class Settings : LocalSettings
    {
        [CommandOption("--check")]
        [Description("Call the API once per account (free) to check the login and read the balance")]
        public bool Check { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        settings.ApplyOutputMode();

        var store = SecretStoreFactory.Create();
        var config = ConfigStore.Load();
        var accounts = new List<object>();

        foreach (var (name, account) in config.Accounts.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var entry = new Dictionary<string, object?>
            {
                ["name"] = name,
                ["login"] = account.Login,
                ["sandbox"] = account.Sandbox,
                ["addedAt"] = account.AddedAt
            };
            await AddStatus(entry, name, account, store, settings.Check);
            accounts.Add(entry);
        }

        Output.WriteObject(new Dictionary<string, object?>
        {
            ["accounts"] = accounts,
            ["count"] = accounts.Count,
            ["secretStore"] = store.Name,
            ["configDir"] = ConfigStore.ConfigDir
        });

        return 0;
    }

    private static async Task AddStatus(Dictionary<string, object?> entry, string name, AccountConfig account,
        ISecretStore store, bool check)
    {
        var secrets = AccountSecrets.Load(store, name);
        if (secrets is null)
        {
            entry["status"] = "missing_credentials";
            return;
        }

        // Without --check this is what is actually known locally: a password is stored, and
        // whether it still works is a question only DataForSEO can answer.
        if (!check)
        {
            entry["status"] = "stored";
            return;
        }

        try
        {
            var client = new DataForSeoClient(new Credentials(account.Login, secrets.Password, account.BaseUrl), TimeSpan.FromSeconds(60));
            var (user, doc) = await UserData.FetchAsync(client);
            doc.Dispose();
            entry["status"] = "valid";
            entry["balance"] = user.Balance;
            entry["currency"] = user.Currency;
        }
        catch (DataForSeoException ex) when (ex.Code is ErrorCode.AuthRequired or ErrorCode.PaymentRequired)
        {
            entry["status"] = ex.Code == ErrorCode.PaymentRequired ? "no_funds" : "rejected";
        }
        catch (Exception)
        {
            entry["status"] = "unreachable";
        }
    }
}
