namespace DataForSeo.Console.Infrastructure;

/// <summary>
/// DataForSEO answers almost everything with HTTP 200 and puts the outcome in <c>status_code</c>,
/// once for the whole request and once per task. The full list is at
/// https://docs.dataforseo.com/v3/appendix/errors/ (and <c>dataforseo appendix errors</c>).
/// </summary>
public static class StatusCodes
{
    public const int Ok = 20000;
    public const int TaskCreated = 20100;

    /// <summary>"Task completed with partial results" - not charged, and the data that came back is usable.</summary>
    public const int PartialResults = 40106;

    public const int RateLimitPerMinute = 40202;
    public const int TooManySimultaneous = 40209;

    public static bool IsSuccess(int code) => code is Ok or TaskCreated or PartialResults;

    /// <summary>Worth retrying after a pause, without changing the request.</summary>
    public static bool IsRetryable(int code) => code is RateLimitPerMinute or TooManySimultaneous;

    public static DataForSeoException ToException(int code, string? message, string? detail)
    {
        var text = string.IsNullOrWhiteSpace(message) ? $"DataForSEO status {code}." : $"{message.Trim().TrimEnd('.').TrimEnd()}. (DataForSEO {code})";

        return code switch
        {
            40100 or 40104 or 40201 or 40207 => DataForSeoException.Auth(text, detail,
                code switch
                {
                    40104 => "Stop. The DataForSEO account must be verified at https://app.dataforseo.com/ first.",
                    40207 => "Stop. Add this machine's IP to the whitelist at https://app.dataforseo.com/api-access, or clear the whitelist.",
                    40201 => "Stop. DataForSEO paused the account; the owner has to contact DataForSEO support.",
                    _ => "Check the login and API password at https://app.dataforseo.com/api-access, then: dataforseo accounts add <name> --login <email> --force"
                }),

            40200 or 40203 or 40210 => new DataForSeoException(ErrorCode.PaymentRequired, text, detail,
                code == 40203
                    ? "Stop. The account's cost limit is reached; raise it at https://app.dataforseo.com/api-settings."
                    : "Stop. The account balance is too low; top it up at https://app.dataforseo.com/."),

            40202 or 40205 or 40206 or 40209 => new DataForSeoException(ErrorCode.RateLimited, text, detail,
                "Back off before retrying."),

            40400 or 40401 or 40402 or 40403 or 40404 or 40105 or 40102 => DataForSeoException.NotFound(text, detail),

            40601 or 40602 => new DataForSeoException(ErrorCode.Pending, text, detail,
                "The task is not finished. Wait, then call task-get again (or poll tasks-ready)."),

            40101 or 40103 or 40107 or 50000 or 50001 or 50303 or 50304 or 50401 or 50402 =>
                new DataForSeoException(ErrorCode.Network, text, detail, "Retry once, then stop."),

            >= 40000 and < 50000 => new DataForSeoException(ErrorCode.InvalidInput, text, detail,
                "Check the fields with: dataforseo describe <command>"),

            _ => new DataForSeoException(ErrorCode.Error, text, detail)
        };
    }
}
