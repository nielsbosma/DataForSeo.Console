using System.Text.Json;

namespace DataForSeo.Console.Storage;

/// <summary>
/// Everything secret about one account, stored as one keystore entry. DataForSEO has no tokens:
/// every call sends the login and the API password (not the dashboard password) as Basic auth.
/// </summary>
public sealed class AccountSecrets
{
    public string Password { get; set; } = "";

    public static AccountSecrets? Load(ISecretStore store, string name)
    {
        var raw = store.Get(SecretKeys.Account(name));
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            var secrets = JsonSerializer.Deserialize<AccountSecrets>(raw);
            return string.IsNullOrEmpty(secrets?.Password) ? null : secrets;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save(ISecretStore store, string name) =>
        store.Set(SecretKeys.Account(name), JsonSerializer.Serialize(this));
}
