using System.CommandLine;
using System.Text.Encodings.Web;
using System.Text.Json;
using NexusLookup.Core;

namespace NexusLookup.Cli;

/// <summary>
/// The part every command shares: run the operation, print the result as text or JSON
/// to stdout, and turn Core's exceptions into a message on stderr plus an exit code.
/// </summary>
internal static class Runner
{
    public const int Ok = 0;
    public const int ApiError = 1;
    public const int InvalidInput = 2;
    public const int NotFound = 3;
    public const int RateLimited = 4;
    public const int ApiKey = 5;
    public const int Cancelled = 130; // the usual exit code for Ctrl+C

    /// <summary>
    /// Where the personal API key is read from. Program.cs reads it and hands it to Core.
    /// There is no command-line option for it on purpose: a key typed there ends up in the
    /// shell history and in process listings.
    /// </summary>
    public const string ApiKeyVariable = "NEXUSMODS_API_KEY";

    /// <summary>Recursive, so it can be written after any subcommand: "search ... --json".</summary>
    public static readonly Option<bool> Json = new("--json")
    {
        Description = "Print the result as JSON instead of text.",
        Recursive = true,
    };

    private static readonly JsonSerializerOptions JsonOutput = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        // The default encoder writes apostrophes and non-English letters as \uXXXX escapes,
        // which is only needed when JSON is embedded in HTML. This keeps the output readable.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static async Task<int> RunAsync<T>(ParseResult parse, Func<Task<T>> operation, Func<T, string> toText)
    {
        try
        {
            var result = await operation();

            Console.Out.WriteLine(parse.GetValue(Json)
                ? JsonSerializer.Serialize(result, JsonOutput)
                : toText(result));

            return Ok;
        }
        catch (NexusException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");

            if (ex is ApiKeyException)
            {
                // Core does not know where this host gets the key from, so that part is said here.
                Console.Error.WriteLine($"Set the {ApiKeyVariable} environment variable to your personal API key (nexusmods.com, Settings, API keys), then start a new terminal. Do not put the key on a command line or into a file.");
            }

            return ex switch
            {
                InvalidInputException => InvalidInput,
                NotFoundException => NotFound,
                ApiKeyException => ApiKey,
                // Stopped by the API, or by this tool's own gate before anything was sent.
                RateLimitedException or ThrottledException => RateLimited,
                _ => ApiError,
            };
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("error: cancelled");
            return Cancelled;
        }
    }
}
