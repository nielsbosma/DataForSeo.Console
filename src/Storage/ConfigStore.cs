using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace DataForSeo.Console.Storage;

public sealed class AccountConfig
{
    /// <summary>The API login (the account's email address), sent as the Basic auth user name.</summary>
    public string Login { get; set; } = "";

    /// <summary>
    /// <c>true</c> sends every call to sandbox.dataforseo.com, which is free and answers with
    /// dummy data in the real response shape.
    /// </summary>
    public bool Sandbox { get; set; }

    /// <summary>The login <c>appendix/user_data</c> reported when the account was added.</summary>
    public string Identity { get; set; } = "";

    public string AddedAt { get; set; } = "";

    [YamlIgnore]
    public string BaseUrl => Sandbox ? "https://sandbox.dataforseo.com/v3/" : "https://api.dataforseo.com/v3/";
}

public sealed class DataForSeoConfig
{
    public int Version { get; set; } = 1;
    public Dictionary<string, AccountConfig> Accounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Non-secret account metadata in a readable YAML file. The API password never lands here - it
/// goes to <see cref="ISecretStore"/>.
/// </summary>
public static class ConfigStore
{
    public static string ConfigDir
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable("DATAFORSEO_CONFIG_DIR");
            if (!string.IsNullOrWhiteSpace(overridden)) return overridden;

            if (OperatingSystem.IsWindows())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "dataforseo-cli");

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            if (OperatingSystem.IsMacOS())
                return Path.Combine(home, "Library", "Application Support", "dataforseo-cli");

            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            return Path.Combine(string.IsNullOrWhiteSpace(xdg) ? Path.Combine(home, ".config") : xdg, "dataforseo-cli");
        }
    }

    public static string ConfigPath => Path.Combine(ConfigDir, "config.yaml");
    public static string LockPath => Path.Combine(ConfigDir, ".lock");

    public static void EnsureDir()
    {
        var dir = ConfigDir;
        if (Directory.Exists(dir)) return;
        Directory.CreateDirectory(dir);
        RestrictToOwner(dir);
    }

    public static DataForSeoConfig Load()
    {
        var path = ConfigPath;
        if (!File.Exists(path)) return new DataForSeoConfig();

        var yaml = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(yaml)) return new DataForSeoConfig();

        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();

        var config = deserializer.Deserialize<DataForSeoConfig>(yaml) ?? new DataForSeoConfig();

        // Account lookup must be case-insensitive; YamlDotNet builds an ordinal dictionary.
        config.Accounts = new Dictionary<string, AccountConfig>(config.Accounts, StringComparer.OrdinalIgnoreCase);
        return config;
    }

    public static void Save(DataForSeoConfig config)
    {
        EnsureDir();

        var serializer = new SerializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        AtomicWrite(ConfigPath, serializer.Serialize(config));
    }

    /// <summary>Write to a temp file in the same directory, then replace - never a partial config.</summary>
    public static void AtomicWrite(string path, string contents)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, contents);
        RestrictToOwner(temp);
        File.Move(temp, path, overwrite: true);
    }

    public static void AtomicWrite(string path, byte[] contents)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, contents);
        RestrictToOwner(temp);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>0600 on Unix. On Windows the DPAPI blob is already user-scoped.</summary>
    public static void RestrictToOwner(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            var mode = Directory.Exists(path)
                ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                : UnixFileMode.UserRead | UnixFileMode.UserWrite;
            File.SetUnixFileMode(path, mode);
        }
        catch (Exception)
        {
            // Best effort - a filesystem that cannot express permissions is not a reason to fail.
        }
    }
}
