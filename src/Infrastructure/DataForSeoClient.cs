using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace DataForSeo.Console.Infrastructure;

public sealed record Credentials(string Login, string Password, string BaseUrl);

/// <summary>
/// HTTP against <c>https://api.dataforseo.com/v3/</c> (or the sandbox) as one account. Paths are
/// relative to that base, e.g. <c>serp/google/organic/live/advanced</c>.
///
/// DataForSEO reports most failures inside an HTTP 200, as a <c>status_code</c> on the request and
/// on each task, so success is decided from the body, not the status line. Rate limits (HTTP 429,
/// 40202 per minute, 40209 simultaneous) are retried with backoff because they are routine for a
/// batch of calls rather than a sign that the call is wrong.
/// </summary>
public sealed class DataForSeoClient
{
    private const int MaxRateLimitRetries = 4;

    // Live endpoints can legitimately take minutes (resolve_goto_urls alone adds 40 seconds), so
    // the timeout is per request rather than on the shared client.
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly Credentials _credentials;
    private readonly TimeSpan _timeout;

    public DataForSeoClient(Credentials credentials, TimeSpan? timeout = null)
    {
        _credentials = credentials;
        _timeout = timeout ?? TimeSpan.FromMinutes(5);
    }

    public string BaseUrl => _credentials.BaseUrl;

    public Task<JsonDocument> GetAsync(string path) => SendAsync(HttpMethod.Get, path, null);

    public Task<JsonDocument> PostAsync(string path, string json) => SendAsync(HttpMethod.Post, path, json);

    public async Task<JsonDocument> SendAsync(HttpMethod method, string path, string? json)
    {
        var attempt = 0;
        var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_credentials.Login}:{_credentials.Password}"));

        while (true)
        {
            using var request = new HttpRequestMessage(method, new Uri(new Uri(_credentials.BaseUrl), path));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", auth);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.UserAgent.ParseAdd("DataForSeo.Console");
            if (json is not null)
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");

            using var cts = new CancellationTokenSource(_timeout);
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cts.Token);
            var body = await response.Content.ReadAsStringAsync(cts.Token);
            var status = (int)response.StatusCode;

            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < MaxRateLimitRetries)
            {
                await Task.Delay(response.Headers.RetryAfter?.Delta ?? Backoff(attempt++));
                continue;
            }

            JsonDocument? doc = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(body)) doc = JsonDocument.Parse(body);
            }
            catch (JsonException)
            {
                // Handled below: a non-JSON answer is an error whatever the status line says.
            }

            if (doc is null)
                throw HttpFailure(status, body, response.Content.Headers.ContentType?.MediaType);

            var root = doc.RootElement;
            var code = StatusCode(root);

            if (code is int c && StatusCodes.IsRetryable(c) && attempt < MaxRateLimitRetries)
            {
                doc.Dispose();
                await Task.Delay(Backoff(attempt++));
                continue;
            }

            if (code is int top && !StatusCodes.IsSuccess(top))
            {
                var message = Message(root);
                doc.Dispose();
                throw StatusCodes.ToException(top, message, $"HTTP {status}; {method.Method} {path}");
            }

            if (code is null && !response.IsSuccessStatusCode)
            {
                doc.Dispose();
                throw HttpFailure(status, body, "application/json");
            }

            CheckTasks(root, method, path);
            return doc;
        }
    }

    /// <summary>
    /// A request carries up to 100 tasks, each with its own status. When every task failed the call
    /// failed, and the first task's status decides the exit code; when only some did, the response is
    /// still worth printing, so the failures are reported on stderr.
    /// </summary>
    private static void CheckTasks(JsonElement root, HttpMethod method, string path)
    {
        if (!root.TryGetProperty("tasks", out var tasks) || tasks.ValueKind != JsonValueKind.Array) return;

        var all = tasks.EnumerateArray().ToList();
        if (all.Count == 0) return;

        var failed = all.Where(t => StatusCode(t) is int c && !StatusCodes.IsSuccess(c)).ToList();
        if (failed.Count == 0) return;

        string Describe(JsonElement t) =>
            $"task {(t.TryGetProperty("id", out var id) ? id.GetString() : "?")}: {StatusCode(t)} {Message(t)}";

        if (failed.Count == all.Count)
        {
            var first = failed[0];
            var detail = string.Join("; ", failed.Take(5).Select(Describe)) +
                         (failed.Count > 5 ? $" (and {failed.Count - 5} more)" : "");
            throw StatusCodes.ToException(StatusCode(first)!.Value, Message(first), $"{method.Method} {path}; {detail}");
        }

        foreach (var t in failed.Take(10))
            System.Console.Error.WriteLine($"warning: {Describe(t)}");
        System.Console.Error.WriteLine($"warning: {failed.Count} of {all.Count} tasks failed; the rest are in the output.");
    }

    private static int? StatusCode(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty("status_code", out var c) && c.TryGetInt32(out var code)
            ? code
            : null;

    private static string? Message(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty("status_message", out var m) &&
        m.ValueKind == JsonValueKind.String
            ? m.GetString()
            : null;

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Pow(2, attempt + 1));

    private static DataForSeoException HttpFailure(int status, string body, string? contentType)
    {
        var excerpt = body.Length > 500 ? body[..500] + "..." : body;
        var detail = $"HTTP {status}" + (excerpt.Length == 0 ? "" : ": " + excerpt.Trim());

        return status switch
        {
            401 => DataForSeoException.Auth("DataForSEO rejected the login and password.", detail,
                "Check them at https://app.dataforseo.com/api-access, then: dataforseo accounts add <name> --login <email> --force"),
            402 => new DataForSeoException(ErrorCode.PaymentRequired, "DataForSEO needs payment before this call.", detail,
                "Stop. Top up the balance at https://app.dataforseo.com/."),
            403 => DataForSeoException.Auth("This account is not allowed to call that endpoint.", detail),
            404 => DataForSeoException.NotFound("No such endpoint or resource.", detail),
            429 => new DataForSeoException(ErrorCode.RateLimited, "Rate limited by DataForSEO.", detail, "Back off before retrying."),
            >= 500 => new DataForSeoException(ErrorCode.Network, "DataForSEO returned a server error.", detail,
                "Retry once, then stop."),
            >= 200 and < 300 => new DataForSeoException(ErrorCode.Error,
                $"DataForSEO answered with {contentType ?? "an empty body"}, not JSON.", detail),
            _ => new DataForSeoException(ErrorCode.Error, "The request failed.", detail)
        };
    }
}
