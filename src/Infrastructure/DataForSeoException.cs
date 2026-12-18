namespace DataForSeo.Console.Infrastructure;

/// <summary>
/// Exit codes, doubling as the machine-readable <c>code:</c> field in the error envelope.
/// An agent branches on these, so they must stay stable. 0-7 mean the same as in the other
/// .Console tools; 8 and 9 are DataForSEO's own.
/// </summary>
public enum ErrorCode
{
    Ok = 0,
    Error = 1,
    Network = 2,
    AuthRequired = 3,
    NotFound = 4,
    RateLimited = 5,
    InvalidInput = 6,
    NoAccount = 7,
    PaymentRequired = 8,
    Pending = 9
}

public static class ErrorCodes
{
    public static string Name(ErrorCode code) => code switch
    {
        ErrorCode.Ok => "ok",
        ErrorCode.Network => "network",
        ErrorCode.AuthRequired => "auth_required",
        ErrorCode.NotFound => "not_found",
        ErrorCode.RateLimited => "rate_limited",
        ErrorCode.InvalidInput => "invalid_input",
        ErrorCode.NoAccount => "no_account",
        ErrorCode.PaymentRequired => "payment_required",
        ErrorCode.Pending => "pending",
        _ => "error"
    };
}

public class DataForSeoException : Exception
{
    public ErrorCode Code { get; }

    /// <summary>Extra context - the upstream status code and message, the list of known accounts, and so on.</summary>
    public string? Detail { get; }

    /// <summary>A literal command that fixes this. Agents surface it verbatim.</summary>
    public string? Remediation { get; }

    public DataForSeoException(ErrorCode code, string message, string? detail = null, string? remediation = null)
        : base(message)
    {
        Code = code;
        Detail = detail;
        Remediation = remediation;
    }

    public static DataForSeoException Invalid(string message, string? remediation = null) =>
        new(ErrorCode.InvalidInput, message, remediation: remediation);

    public static DataForSeoException NotFound(string message, string? detail = null) =>
        new(ErrorCode.NotFound, message, detail);

    public static DataForSeoException Auth(string message, string? detail = null, string? remediation = null) =>
        new(ErrorCode.AuthRequired, message, detail, remediation);
}
