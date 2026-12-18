using System.Text.Json;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace DataForSeo.Console.Infrastructure;

public static class YamlOutput
{
    // Location codes, ids and zip codes can arrive as strings that look like numbers.
    // Unquoted, a YAML reader would turn "0150" into 150; quoting keeps the type the API sent.
    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithQuotingNecessaryStrings()
        .Build();

    public static void Write(JsonDocument doc)
    {
        var obj = JsonToObject(doc.RootElement);
        System.Console.WriteLine(Serializer.Serialize(obj).TrimEnd());
    }

    public static void WriteObject(object obj)
    {
        System.Console.WriteLine(Serialize(obj));
    }

    public static string Serialize(object obj) => Serializer.Serialize(obj).TrimEnd();

    private static object? JsonToObject(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => JsonToObject(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Select(JsonToObject).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };
}
