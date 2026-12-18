using System.Text.Json;
using DataForSeo.Console.Infrastructure;

namespace DataForSeo.Console.Auth;

/// <summary>
/// Reads <c>appendix/user_data</c>, the free call that says whose credentials these are and what is
/// left on the account. It is how <c>accounts add</c> and <c>accounts test</c> verify a login.
/// </summary>
public sealed record UserData(string Login, double? Balance, string? Currency, JsonElement Raw)
{
    public const string Path = "appendix/user_data";

    public static async Task<(UserData Data, JsonDocument Doc)> FetchAsync(DataForSeoClient client)
    {
        var doc = await client.GetAsync(Path);
        var result = FirstResult(doc.RootElement);

        var login = Str(result, "login") ?? "";
        double? balance = null;
        string? currency = null;
        if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("money", out var money) &&
            money.ValueKind == JsonValueKind.Object)
        {
            if (money.TryGetProperty("balance", out var b) && b.TryGetDouble(out var value)) balance = value;
            currency = Str(money, "currency");
        }

        return (new UserData(login, balance, currency ?? "USD", result), doc);
    }

    private static JsonElement FirstResult(JsonElement root)
    {
        if (root.TryGetProperty("tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array)
            foreach (var task in tasks.EnumerateArray())
                if (task.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Array)
                    foreach (var item in result.EnumerateArray())
                        return item;
        return default;
    }

    private static string? Str(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
