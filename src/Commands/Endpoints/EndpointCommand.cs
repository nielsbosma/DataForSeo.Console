using System.Text.Json;
using System.Text.Json.Nodes;
using DataForSeo.Console.Auth;
using DataForSeo.Console.Catalog;
using DataForSeo.Console.Infrastructure;
using Spectre.Console.Cli;

namespace DataForSeo.Console.Commands.Endpoints;

/// <summary>
/// The one command class behind all generated endpoint commands. Program.cs registers it once per
/// endpoint with the <see cref="EndpointLeaf"/> attached through Spectre's <c>WithData</c>.
/// </summary>
public sealed class EndpointCommand<TSettings> : AsyncCommand<TSettings> where TSettings : EndpointSettings
{
    public override async Task<int> ExecuteAsync(CommandContext context, TSettings settings, CancellationToken cancellationToken)
    {
        settings.ApplyOutputMode();

        var leaf = context.Data as EndpointLeaf
                   ?? throw new InvalidOperationException("Command registered without its endpoint.");
        var endpoint = leaf.Pick(settings.PathValue);

        var path = endpoint.Path;
        foreach (var param in endpoint.PathParams ?? [])
        {
            var value = settings.PathValue;
            if (string.IsNullOrWhiteSpace(value))
                throw DataForSeoException.Invalid($"{leaf.CommandLine} needs the {param.Name}.");
            path = path.Replace("{" + param.Name + "}", Uri.EscapeDataString(value.Trim()));
        }
        path = RequestPath.WithQuery(path, RequestPath.Pairs(settings.Query));

        JsonArray? body = null;
        if (endpoint.IsPost && settings is PostSettings post)
            body = TaskBody.Build(post.Data, post.Set, endpoint, leaf.CommandLine);

        if (settings.DryRun)
        {
            Output.WriteObject(new Dictionary<string, object?>
            {
                ["method"] = endpoint.Method,
                ["url"] = (string.IsNullOrWhiteSpace(settings.Account)
                    ? "https://api.dataforseo.com/v3/"
                    : AccountResolver.Resolve(settings.Account).Config.BaseUrl) + path,
                ["body"] = body is null ? null : Json.ToObject(JsonDocument.Parse(body.ToJsonString()).RootElement)
            }.Where(kv => kv.Value is not null).ToDictionary());
            return 0;
        }

        var client = settings.CreateClient();
        using var doc = await client.SendAsync(new HttpMethod(endpoint.Method), path, body?.ToJsonString());

        if (settings.Result)
            Output.WriteObject(Results(doc));
        else
            Output.Write(doc);
        return 0;
    }

    /// <summary>Every task's <c>result</c> array, concatenated: what is left once the envelope is peeled off.</summary>
    public static List<object?> Results(JsonDocument doc)
    {
        var results = new List<object?>();
        if (!doc.RootElement.TryGetProperty("tasks", out var tasks) || tasks.ValueKind != JsonValueKind.Array)
            return results;

        foreach (var task in tasks.EnumerateArray())
        {
            if (!task.TryGetProperty("result", out var result)) continue;
            if (result.ValueKind == JsonValueKind.Array)
                results.AddRange(result.EnumerateArray().Select(Json.ToObject));
            else if (result.ValueKind != JsonValueKind.Null)
                results.Add(Json.ToObject(result));
        }
        return results;
    }
}
