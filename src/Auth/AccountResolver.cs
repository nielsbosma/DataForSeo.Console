using DataForSeo.Console.Infrastructure;
using DataForSeo.Console.Storage;

namespace DataForSeo.Console.Auth;

public sealed record ResolvedAccount(string Name, AccountConfig Config, Credentials Credentials);

/// <summary>
/// The account is always explicit - no stored default, no environment variable, no implicit
/// fallback when only one account is configured.
///
/// Every DataForSEO call costs money on the account it runs as, and a sandbox account answers
/// with dummy data. An agent working from a summarized transcript that silently picked "the"
/// account would either bill the wrong client or report fake numbers as real ones.
/// </summary>
public static class AccountResolver
{
    public static ResolvedAccount Resolve(string? requested)
    {
        var config = ConfigStore.Load();

        if (string.IsNullOrWhiteSpace(requested))
            throw new DataForSeoException(
                ErrorCode.NoAccount,
                "No account specified. Pass --account <name>.",
                Describe(config),
                "dataforseo accounts list");

        var name = config.Accounts.Keys.FirstOrDefault(k => k.Equals(requested, StringComparison.OrdinalIgnoreCase));

        if (name is null || !config.Accounts.TryGetValue(name, out var account))
            throw new DataForSeoException(
                ErrorCode.NoAccount,
                $"No account named '{requested}'.",
                Describe(config),
                "dataforseo accounts list");

        // A config entry with no secrets is an account that was half-removed, or one whose
        // keystore entry was cleared behind our back. Either way re-adding is the fix.
        var secrets = AccountSecrets.Load(SecretStoreFactory.Create(), name)
            ?? throw new DataForSeoException(
                ErrorCode.AuthRequired,
                $"Account '{name}' has no stored password.",
                "The config entry exists but the keystore has nothing under it.",
                $"dataforseo accounts add {name} --login {account.Login} --force");

        return new ResolvedAccount(name, account, new Credentials(account.Login, secrets.Password, account.BaseUrl));
    }

    private static string Describe(DataForSeoConfig config)
    {
        if (config.Accounts.Count == 0)
            return "No accounts are configured yet. Run 'dataforseo accounts add <name> --login <email>'.";

        var listed = config.Accounts
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => $"{kv.Key} ({kv.Value.Login}{(kv.Value.Sandbox ? ", sandbox" : "")})");

        return "Configured accounts: " + string.Join(", ", listed);
    }
}
