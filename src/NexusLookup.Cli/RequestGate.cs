using System.Diagnostics;
using System.Net;
using System.Text.Json;
using NexusLookup.Core;

namespace NexusLookup.Cli;

/// <summary>
/// The gate stopped a request, or stops the ones that follow: this tool's own hourly budget
/// is used up, too many requests are already waiting, or the API asked for a wait that is not
/// over. The message always ends with how long to wait.
/// </summary>
internal sealed class ThrottledException(string reason, TimeSpan retryAfter)
    : NexusException($"{reason} Try again in {Seconds(retryAfter)}.")
{
    /// <summary>How long to wait before the gate would let a command through again.</summary>
    public TimeSpan RetryAfter { get; } = retryAfter;

    private static string Seconds(TimeSpan wait)
    {
        var seconds = Math.Max(1, (long)Math.Ceiling(wait.TotalSeconds));
        return seconds == 1 ? "1 second" : $"{seconds} seconds";
    }
}

/// <summary>
/// The gate could not read or write its state file. The request is not sent in that case:
/// sending without the gate would be sending unthrottled.
/// </summary>
internal sealed class ThrottleStateException(string message, Exception? innerException = null)
    : NexusException(message, innerException);

/// <summary>
/// Keeps every copy of this tool on the machine, together, well under the Nexus Mods API's
/// rate limit. Each command line is its own process and knows nothing of the others, so what
/// they share is a small state file: the start times of the requests of the last hour, and the
/// time until which the API asked for no more requests.
///
/// The file is opened exclusively, which is the lock, and only for the moment it takes to read
/// it, decide and write it back. It is never held while waiting or while a request is under
/// way, so several commands can run at the same time.
///
/// Before a request is sent the gate does three things:
/// - Spacing: the request gets the next free start time, one second after the last one given
///   out by any process, and waits for it.
/// - Budget: it refuses once 300 requests were started in the last hour.
/// - Back-off: it refuses while a wait that the API asked for with HTTP 429 is not over.
///
/// Waiting for a turn before the first attempt is not a retry. The gate never sends a request
/// twice, and a refusal is an error the caller sees, never a silent wait of minutes.
/// </summary>
internal sealed class RequestGate(
    HttpMessageHandler inner,
    string stateFile,
    Func<DateTimeOffset> utcNow,
    Func<TimeSpan, CancellationToken, Task> delay) : DelegatingHandler(inner)
{
    // The documented limits are 20,000 requests in 24 hours and, once that is used up, 500 an
    // hour. Nexus does not say what they are counted against or whether there is a limit on
    // bursts, and responses to requests without a key carry no quota headers (checked
    // 2027-01-01), so the tool can only count for itself and keep a wide margin.
    // 300 an hour is under the 500 that applies in the worst case, and caps a day at 7,200.
    public const int HourlyBudget = 300;
    private static readonly TimeSpan BudgetWindow = TimeSpan.FromHours(1);

    // The most requests one command sends: find-file with a game (NexusCatalog.FindFileAsync).
    // The gate sees requests, but a caller retries whole commands. So when the budget is used
    // up, the time to try again is when a whole command fits, not when one request does:
    // otherwise "show" would spend each place that frees up on its first request and be
    // refused on its second, again and again.
    private const int RequestsPerCommand = 3;

    /// <summary>The shortest time between the starts of two requests, across all processes.</summary>
    public static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1);

    /// <summary>The longest a request waits for its turn. A longer queue is refused instead.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    // The documented daily quota starts again every 24 hours, so no wait the API asks for
    // should be longer. A longer one is cut to this when it is written down, and one found in
    // the file that is further ahead was written before the clock was set back, and is
    // ignored. Without this bound a wrong clock or a wrong header could stop every command
    // for days, with nothing to end it but deleting the file.
    private static readonly TimeSpan MaxBackOff = TimeSpan.FromHours(24);

    private static readonly TimeSpan LockRetryInterval = TimeSpan.FromMilliseconds(15);

    private static readonly JsonSerializerOptions StateJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>
    /// How long to keep trying to open the state file while another program has it open.
    /// Other copies of this tool hold it for a moment only, and so does a virus scanner that
    /// looks at it after a write. Tests shorten this.
    /// </summary>
    public TimeSpan LockTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The most time the gate can add to one request: the wait for a turn, and three turns at
    /// the state file (before the wait, after it, and to write down a 429). The host adds this
    /// to the HttpClient's timeout, which also runs while the gate holds a request.
    /// </summary>
    public TimeSpan LongestDelay => MaxWait + (LockTimeout * 3);

    /// <summary>What the state file holds. Both values are UTC times.</summary>
    private sealed record State(List<DateTimeOffset>? RequestStarts, DateTimeOffset? BlockedUntil);

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var wait = await UseStateAsync(Reserve, cancellationToken);

        if (wait > TimeSpan.Zero)
        {
            await delay(wait, cancellationToken);

            // Another process may have been told to back off while this one waited for its
            // turn. Several commands started together are exactly when that happens, so look
            // again rather than send a request the API has just asked not to get.
            await UseStateAsync(
                (state, now) =>
                {
                    ThrowIfBlocked(state, now);
                    return ((State?)null, true);
                },
                cancellationToken);
        }

        var response = await base.SendAsync(request, cancellationToken);

        if (response.StatusCode != HttpStatusCode.TooManyRequests)
        {
            return response;
        }

        DateTimeOffset blockedUntil;
        try
        {
            // Not the request's cancellation token: the 429 has arrived, and neither Ctrl+C
            // nor the timeout should keep it from being written down for the other
            // processes. The lock timeout still bounds how long this takes.
            blockedUntil = await UseStateAsync(
                (state, now) => RecordBackOff(state, now, response), CancellationToken.None);
        }
        catch (ThrottleStateException)
        {
            // The back-off could not be written down. The rate limit itself is the error
            // that matters, and Core reports it from this response, so let it through.
            return response;
        }

        if (response.Headers.RetryAfter is null)
        {
            // Core would report this as a rate limit with no time to wait, while the gate has
            // just set one. The caller needs that time now, not from the next command's error.
            response.Dispose();
            throw new ThrottledException(
                "The Nexus Mods API answered with HTTP 429 (rate limited) and did not say how long to wait, so this tool sends nothing before the next full hour GMT, when the documented hourly quota starts again.",
                blockedUntil - utcNow());
        }

        return response;
    }

    /// <summary>
    /// Gives the request its start time and returns how long it has to wait for it, or throws
    /// <see cref="ThrottledException"/> when it may not be sent.
    /// </summary>
    private static (State?, TimeSpan) Reserve(State state, DateTimeOffset now)
    {
        ThrowIfBlocked(state, now);

        // Only the last hour counts toward the budget. A time further ahead than any queue
        // can reach was written before the clock was set back: without dropping it, the tool
        // would wait for, or count, a request that lies hours in the future.
        // The gate's own writes keep the list in order, but nothing below relies on that, so a
        // file that was edited by hand cannot mislead it.
        var starts = (state.RequestStarts ?? [])
            .Where(start => start > now - BudgetWindow && start <= now + MaxWait)
            .ToList();

        if (starts.Count >= HourlyBudget)
        {
            // See RequestsPerCommand: the wait is until a whole command fits.
            var roomForACommand = starts.Order().ElementAt(RequestsPerCommand - 1) + BudgetWindow;
            throw new ThrottledException(
                $"This tool's own limit of {HourlyBudget} requests an hour, which keeps it well under the Nexus Mods API's rate limit, is used up. This request was not sent.",
                roomForACommand - now);
        }

        var slot = now;
        if (starts.Count > 0 && starts.Max() + Spacing > now)
        {
            slot = starts.Max() + Spacing;
        }

        if (slot - now > MaxWait)
        {
            // The wait given is until every request now in the queue has started.
            throw new ThrottledException(
                "Too many requests from this tool are already waiting for their turn. This request was not sent.",
                slot - now);
        }

        // The start time is kept even if the request then fails or is cancelled: it may have
        // reached the API, and counting one too many is the safe mistake.
        starts.Add(slot);

        // A back-off that was still running has thrown above. Any one left is over, or was
        // ignored as left from before a clock change, and is cleared.
        return (new State(starts, BlockedUntil: null), slot - now);
    }

    /// <summary>The time until which the API asked for no requests, if that wait is still running.</summary>
    private static DateTimeOffset? RunningBackOff(State state, DateTimeOffset now) =>
        state.BlockedUntil is { } until && until > now && until <= now + MaxBackOff ? until : null;

    private static void ThrowIfBlocked(State state, DateTimeOffset now)
    {
        if (RunningBackOff(state, now) is { } until)
        {
            throw new ThrottledException(
                "The Nexus Mods API answered an earlier request with HTTP 429 (rate limited), and the wait after it is not over. This request was not sent.",
                until - now);
        }
    }

    /// <summary>
    /// Writes down until when the API asked for no more requests, so that no process sends
    /// one before then, and returns that time. Retry-After is either a number of seconds or a date.
    /// </summary>
    private static (State?, DateTimeOffset) RecordBackOff(State state, DateTimeOffset now, HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;

        // A Retry-After date and the next full hour are both points on the server's clock.
        // Measured from the response's own Date header they become a length of time, which
        // holds even if this machine's clock is off. Against a local clock that runs a little
        // ahead, a date could already seem past, and a wait for the full hour would end just
        // before the server's hour does: the next request would get another 429, and with it
        // a second hour of waiting.
        var serverNow = response.Headers.Date ?? now;

        TimeSpan wait;
        if (retryAfter?.Delta is { } delta)
        {
            wait = delta;
        }
        else if (retryAfter?.Date is { } date)
        {
            wait = date - serverNow;
        }
        else
        {
            // Without a Retry-After value the documented rule is the best guide: the hourly
            // quota starts again at each full hour GMT.
            wait = NextFullHour(serverNow) - serverNow;
        }

        // Cut before it is added to the clock: a date in the year 9999 added to the present
        // time would be past the last date there is, and that is an exception nothing catches.
        if (wait > MaxBackOff)
        {
            wait = MaxBackOff;
        }

        var until = now + wait;

        // Never shorten a wait that another process has already written down.
        return RunningBackOff(state, now) is { } known && known >= until
            ? (null, known)
            : (state with { BlockedUntil = until }, until);
    }

    private static DateTimeOffset NextFullHour(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero).AddHours(1);
    }

    /// <summary>
    /// One turn at the state file: open it exclusively, hand what it holds to
    /// <paramref name="step"/>, and write back the new state if the step returns one.
    /// </summary>
    private async Task<T> UseStateAsync<T>(
        Func<State, DateTimeOffset, (State? NewState, T Result)> step, CancellationToken cancellationToken)
    {
        // A relative path would put the file in whatever folder the tool was started from.
        // The host builds the path from the user's profile folder, which can be missing.
        if (!Path.IsPathFullyQualified(stateFile))
        {
            throw new ThrottleStateException(
                "Could not find the user profile folder for the file this tool uses to stay under the Nexus Mods API's rate limit. This request was not sent.");
        }

        try
        {
            await using var file = await OpenAsync(cancellationToken);

            var (newState, result) = step(Read(file), utcNow());
            if (newState is not null)
            {
                Write(file, newState);
            }

            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ThrottleStateException(
                $"Could not use the file this tool keeps to stay under the Nexus Mods API's rate limit ({stateFile}): {ex.Message} This request was not sent.",
                ex);
        }
    }

    private async Task<FileStream> OpenAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(stateFile)!);

        // Real time on purpose, not the injected clock: this waits for another program to
        // close a file, which takes as long as it takes.
        var waited = Stopwatch.StartNew();

        while (true)
        {
            try
            {
                // FileShare.None is the lock: while this handle is open, every other attempt
                // to open the file fails at once rather than waiting, hence the loop. The
                // system closes the handle when a process ends, so a crash cannot leave the
                // file locked.
                return new FileStream(stateFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException ex) when (ex.GetType() == typeof(IOException) && waited.Elapsed < LockTimeout)
            {
                // "In use by another program" is a plain IOException on every platform. Its
                // subclasses (a missing folder, a path that is too long) will not go away.
                await Task.Delay(LockRetryInterval, cancellationToken);
            }
        }
    }

    /// <summary>
    /// An empty or unreadable file, such as one left half-written by a process that was
    /// killed, counts as no state. That forgets at most an hour of request times and a
    /// running back-off; if the API is still limiting, its next 429 is written down again.
    /// </summary>
    private static State Read(FileStream file)
    {
        if (file.Length > 0)
        {
            try
            {
                if (JsonSerializer.Deserialize<State>(file, StateJson) is { } state)
                {
                    return state;
                }
            }
            catch (JsonException)
            {
            }
        }

        return new State(RequestStarts: null, BlockedUntil: null);
    }

    private static void Write(FileStream file, State state)
    {
        file.Position = 0;
        JsonSerializer.Serialize(file, state, StateJson);

        // The new state is often shorter than the old one, because request times older than
        // an hour are dropped. What is left of the old text would make the file unreadable.
        // The file is cut after the write, not emptied before it, so that a write that fails
        // at once leaves the old state in place.
        file.SetLength(file.Position);
    }
}
