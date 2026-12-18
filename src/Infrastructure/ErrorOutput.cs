using System.Text.Json;

namespace DataForSeo.Console.Infrastructure;

/// <summary>
/// One place where failures are rendered, so the envelope on stderr and the process exit code
/// always agree. Everything an agent needs to decide what to do next is in the envelope:
/// a stable <c>code</c>, the upstream <c>detail</c>, and a <c>remediation</c> command when
/// there is one worth running.
/// </summary>
public static class ErrorOutput
{
    public static int Write(Exception exception)
    {
        var ex = Translate(exception);

        var payload = new Dictionary<string, object?> { ["error"] = ex.Message, ["code"] = ErrorCodes.Name(ex.Code) };
        if (!string.IsNullOrWhiteSpace(ex.Detail)) payload["detail"] = ex.Detail;
        if (!string.IsNullOrWhiteSpace(ex.Remediation)) payload["remediation"] = ex.Remediation;

        var text = Output.UseJson
            ? JsonSerializer.Serialize(payload, Output.Indented)
            : YamlOutput.Serialize(payload);

        System.Console.Error.WriteLine(text);
        return (int)ex.Code;
    }

    private static DataForSeoException Translate(Exception exception) => exception switch
    {
        DataForSeoException ex => ex,

        // Thrown by argument checks that predate the error codes - PathArg and the option
        // validation inside the commands.
        InvalidOperationException ex => DataForSeoException.Invalid(ex.Message),

        // Spectre's own parse errors: an unknown command or option, a missing argument.
        Spectre.Console.Cli.CommandParseException ex => DataForSeoException.Invalid(ex.Message, "Run the command with --help."),
        Spectre.Console.Cli.CommandRuntimeException ex => DataForSeoException.Invalid(ex.Message, "Run the command with --help."),

        HttpRequestException ex => new DataForSeoException(
            ErrorCode.Network, "Could not reach the DataForSEO API.", ex.Message, "Retry once, then stop."),

        TaskCanceledException => new DataForSeoException(
            ErrorCode.Network, "The request timed out (live endpoints can take minutes; raise --timeout).", null, "Retry once, then stop."),

        FileNotFoundException ex => DataForSeoException.Invalid(ex.Message),
        DirectoryNotFoundException ex => DataForSeoException.Invalid(ex.Message),

        _ => new DataForSeoException(ErrorCode.Error, exception.Message, exception.GetType().Name)
    };
}
