using System.ComponentModel;
using DataForSeo.Console.Auth;
using DataForSeo.Console.Infrastructure;
using DataForSeo.Console.Storage;
using Spectre.Console;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Commands.Accounts;

public sealed class AddAccountCommand : AsyncCommand<AddAccountCommand.Settings>
{
    public sealed class Settings : LocalSettings
    {
        [CommandArgument(0, "<NAME>")]
        [Description("Short name for this account, used as --account elsewhere")]
        public string Name { get; init; } = "";

        [CommandOption("--login <EMAIL>")]
        [Description("API login (the account's email address), from https://app.dataforseo.com/api-access")]
        public string? Login { get; init; }

        [CommandOption("--password <PASSWORD>")]
        [Description("API password (not the dashboard password); prompted for, without echo, if omitted")]
        public string? Password { get; init; }

        [CommandOption("--sandbox")]
        [Description("Send this account's calls to sandbox.dataforseo.com: free, with dummy data")]
        public bool Sandbox { get; init; }

        [CommandOption("--force")]
        [Description("Replace the credentials of an account that already exists")]
        public bool Force { get; init; }

        public override ValidationResult Validate()
        {
            if (string.IsNullOrWhiteSpace(Name)) return ValidationResult.Error("An account name is required.");
            if (string.IsNullOrWhiteSpace(Login)) return ValidationResult.Error("--login is required.");
            return base.Validate();
        }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        settings.ApplyOutputMode();

        var name = settings.Name.Trim();
        var login = settings.Login!.Trim();
        var store = SecretStoreFactory.Create();
        var config = ConfigStore.Load();

        var existing = config.Accounts.Keys.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null && !settings.Force)
            throw DataForSeoException.Invalid(
                $"An account named '{existing}' already exists.",
                $"Pick a different name, or replace it: dataforseo accounts add {existing} --login {login} --force");

        name = existing ?? name;

        var password = settings.Password?.Trim();
        if (string.IsNullOrWhiteSpace(password)) password = Prompt(name, login);
        if (string.IsNullOrWhiteSpace(password)) throw DataForSeoException.Invalid("An API password is required.");

        var account = new AccountConfig
        {
            Login = login,
            Sandbox = settings.Sandbox,
            AddedAt = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
        };

        // Verify before storing: credentials that do not work are worse than no account at all,
        // because every later failure looks like a problem with the command being run.
        var client = new DataForSeoClient(new Credentials(login, password, account.BaseUrl), TimeSpan.FromSeconds(60));
        var (user, doc) = await UserData.FetchAsync(client);
        doc.Dispose();
        account.Identity = user.Login.Length > 0 ? user.Login : login;

        using (var _ = await FileLock.AcquireAsync(ConfigStore.LockPath, CancellationToken.None))
        {
            // Secrets go in first: a config entry with no secrets is a broken account, while an
            // orphaned secret is invisible and harmless.
            new AccountSecrets { Password = password }.Save(store, name);

            config = ConfigStore.Load();
            config.Accounts[name] = account;
            ConfigStore.Save(config);
        }

        var result = new Dictionary<string, object?>
        {
            ["status"] = existing is null ? "added" : "replaced",
            ["name"] = name,
            ["login"] = account.Identity,
            ["sandbox"] = account.Sandbox,
            ["balance"] = user.Balance,
            ["currency"] = user.Currency,
            ["secretStore"] = store.Name,
            ["configDir"] = ConfigStore.ConfigDir,
            ["nextStep"] = $"dataforseo appendix user-data --account {name}"
        };

        if (account.Sandbox)
            result["note"] = "Sandbox calls are free and return dummy data in the real shape. Never report sandbox numbers as real.";

        Output.WriteObject(result);
        return 0;
    }

    /// <summary>Prompts on stderr, so stdout stays a clean payload even when the password is typed in.</summary>
    private static string Prompt(string name, string login)
    {
        if (System.Console.IsInputRedirected)
            throw DataForSeoException.Invalid(
                "No API password given and no terminal to prompt on.",
                $"dataforseo accounts add {name} --login {login} --password <api-password>");

        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(System.Console.Error) });

        return console.Prompt(new TextPrompt<string>($"API password for [green]{Markup.Escape(login)}[/]:")
            .Secret()
            .Validate(value => string.IsNullOrWhiteSpace(value)
                ? ValidationResult.Error("Cannot be empty")
                : ValidationResult.Success()));
    }
}
