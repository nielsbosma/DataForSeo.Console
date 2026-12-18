using System.ComponentModel;
using DataForSeo.Console.Infrastructure;
using DataForSeo.Console.Storage;
using Spectre.Console;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Commands.Accounts;

public sealed class RemoveAccountCommand : AsyncCommand<RemoveAccountCommand.Settings>
{
    public sealed class Settings : LocalSettings
    {
        [CommandArgument(0, "<NAME>")]
        [Description("Account name")]
        public string Name { get; init; } = "";

        [CommandOption("--yes")]
        [Description("Skip the confirmation prompt")]
        public bool Yes { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        settings.ApplyOutputMode();

        var store = SecretStoreFactory.Create();
        var config = ConfigStore.Load();

        var name = config.Accounts.Keys.FirstOrDefault(k => k.Equals(settings.Name, StringComparison.OrdinalIgnoreCase))
            ?? throw new DataForSeoException(
                ErrorCode.NoAccount,
                $"No account named '{settings.Name}'.",
                null,
                "dataforseo accounts list");

        var account = config.Accounts[name];

        if (!settings.Yes)
        {
            if (System.Console.IsInputRedirected)
                throw DataForSeoException.Invalid(
                    $"Removing '{name}' needs confirmation and there is no terminal to ask on.",
                    $"dataforseo accounts remove {name} --yes");

            var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(System.Console.Error) });
            if (!console.Confirm($"Remove account [green]{Markup.Escape($"{name} ({account.Login})")}[/]?", false))
                throw DataForSeoException.Invalid("Cancelled.");
        }

        using (var _ = await FileLock.AcquireAsync(ConfigStore.LockPath, CancellationToken.None))
        {
            store.Delete(SecretKeys.Account(name));

            config = ConfigStore.Load();
            config.Accounts.Remove(name);
            ConfigStore.Save(config);
        }

        Output.WriteObject(new Dictionary<string, object?>
        {
            ["status"] = "removed",
            ["name"] = name,
            ["login"] = account.Login,
            // Deleting the local copy does not change the password at DataForSEO.
            ["note"] = "The API password was deleted from this machine. It still works elsewhere until it is changed at https://app.dataforseo.com/api-access."
        });
        return 0;
    }
}
