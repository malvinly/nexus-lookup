using System.Net;
using System.Text.Json;
using NexusLookup.Core.Tests;

namespace NexusLookup.Cli.Tests;

/// <summary>
/// Tests the gate against a real state file in a temporary folder, with a clock the test
/// controls. Each gate built here stands for one process: they share nothing but the file.
/// These tests do not touch the console, so they are free to run beside <see cref="CliTests"/>.
/// </summary>
public sealed class RequestGateTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2027, 1, 1, 12, 30, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "nexus-lookup-tests", Guid.NewGuid().ToString("N"));
    private readonly List<TimeSpan> _waits = [];
    private DateTimeOffset _now = Start;

    private string StateFile => Path.Combine(_folder, "throttle.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>A gate whose waits pass at once and move the clock forward, as real waits would.</summary>
    private RequestGate Gate(HttpMessageHandler network) =>
        new(network, StateFile, () => _now, (wait, _) =>
        {
            _waits.Add(wait);
            _now += wait;
            return Task.CompletedTask;
        });

    /// <summary>A gate whose waits pass at once while the clock stands still, so a queue builds up.</summary>
    private RequestGate GateWithFrozenClock(HttpMessageHandler network) =>
        new(network, StateFile, () => _now, (_, _) => Task.CompletedTask);

    private static FakeHandler Network(int responses = 1) =>
        new(Enumerable.Range(0, responses).Select(_ => FakeHandler.Json("{}")).ToArray());

    private static HttpResponseMessage RateLimited(string? retryAfter)
    {
        var limited = FakeHandler.Json("", HttpStatusCode.TooManyRequests);
        if (retryAfter is not null)
        {
            limited.Headers.Add("Retry-After", retryAfter);
        }

        return limited;
    }

    private static FakeHandler RateLimitedNetwork(string? retryAfter) => new(RateLimited(retryAfter));

    /// <summary>A network that runs the test's own code while a request is under way.</summary>
    private sealed class NetworkThat(Func<Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond();
    }

    private static Task<HttpResponseMessage> Send(RequestGate gate, CancellationToken cancellationToken = default) =>
        new HttpMessageInvoker(gate).SendAsync(
            new HttpRequestMessage(HttpMethod.Post, "https://api.nexusmods.com/v2/graphql"), cancellationToken);

    private List<DateTimeOffset> RequestStarts() =>
        JsonDocument.Parse(File.ReadAllText(StateFile)).RootElement
            .GetProperty("requestStarts").EnumerateArray().Select(start => start.GetDateTimeOffset()).ToList();

    [Fact]
    public async Task The_first_request_goes_out_at_once_and_is_written_down()
    {
        var network = Network();

        var response = await Send(Gate(network));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(network.Requests);
        Assert.Empty(_waits);
        Assert.Equal([Start], RequestStarts());
    }

    [Fact]
    public async Task A_request_from_another_process_right_after_waits_for_its_turn()
    {
        await Send(Gate(Network()));
        _now += TimeSpan.FromMilliseconds(300);
        var second = Network();

        await Send(Gate(second));

        Assert.Equal([TimeSpan.FromMilliseconds(700)], _waits);
        Assert.Single(second.Requests);
        Assert.Equal([Start, Start + TimeSpan.FromSeconds(1)], RequestStarts());
    }

    [Fact]
    public async Task A_request_a_second_or_more_after_the_last_does_not_wait()
    {
        await Send(Gate(Network()));
        _now += TimeSpan.FromSeconds(1);

        await Send(Gate(Network()));

        Assert.Empty(_waits);
    }

    [Fact]
    public async Task The_hourly_budget_refuses_the_next_request_until_a_whole_command_fits()
    {
        var network = Network(RequestGate.HourlyBudget + 3);
        var gate = Gate(network);
        for (var i = 0; i < RequestGate.HourlyBudget; i++)
        {
            await Send(gate);
        }

        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(network)));

        Assert.Equal(RequestGate.HourlyBudget, network.Requests.Count);
        Assert.Contains("300 requests an hour", ex.Message);
        Assert.Contains("This request was not sent.", ex.Message);
        // The 300 requests were one second apart, which moved the clock 299 seconds. A command
        // sends up to three requests, so the wait is until the third of them is an hour old
        // (3,602 seconds after the start), not the first: one free place would let "show"
        // send its first request and refuse its second.
        Assert.Equal(TimeSpan.FromSeconds(3602 - 299), ex.RetryAfter);
        Assert.EndsWith("Try again in 3303 seconds.", ex.Message);

        _now += ex.RetryAfter;
        for (var i = 0; i < 3; i++)
        {
            await Send(Gate(network));
        }

        Assert.Equal(RequestGate.HourlyBudget + 3, network.Requests.Count);
    }

    [Fact]
    public async Task A_429_is_passed_on_and_stops_every_process_until_the_wait_is_over()
    {
        var response = await Send(Gate(RateLimitedNetwork("120")));
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode); // Core reports it as before
        Assert.Equal([Start], RequestStarts()); // writing the wait down keeps the hour's count

        _now += TimeSpan.FromSeconds(20.5);
        var blocked = Network();
        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(blocked)));

        Assert.Empty(blocked.Requests);
        Assert.Equal(TimeSpan.FromSeconds(99.5), ex.RetryAfter);
        Assert.Contains("HTTP 429", ex.Message);
        // Part of a second is rounded up: rounded down, the caller would come back just too early.
        Assert.EndsWith("Try again in 100 seconds.", ex.Message);

        _now += TimeSpan.FromSeconds(99.5);
        await Send(Gate(blocked));
        Assert.Single(blocked.Requests);
    }

    [Fact]
    public async Task A_429_with_a_date_blocks_until_that_date()
    {
        await Send(Gate(RateLimitedNetwork(Start.AddMinutes(5).ToString("R"))));

        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(Network())));

        Assert.Equal(TimeSpan.FromMinutes(5), ex.RetryAfter);
    }

    [Fact]
    public async Task A_429_with_a_date_is_measured_by_the_servers_clock_not_this_machines()
    {
        // The server says it is 12:20 and asks to wait until 12:25. This machine's clock says
        // 12:30, by which that date would already be past and block nothing.
        var limited = RateLimited(Start.AddMinutes(-5).ToString("R"));
        limited.Headers.Date = Start.AddMinutes(-10);
        await Send(Gate(new FakeHandler(limited)));

        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(Network())));

        Assert.Equal(TimeSpan.FromMinutes(5), ex.RetryAfter);
    }

    [Fact]
    public async Task A_429_without_retry_after_says_at_once_that_it_waits_for_the_next_full_hour()
    {
        // Core alone would report this as a rate limit with no time to wait.
        var first = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(RateLimitedNetwork(retryAfter: null))));

        Assert.Equal(TimeSpan.FromMinutes(30), first.RetryAfter); // 12:30 to 13:00
        Assert.Contains("did not say how long to wait", first.Message);
        Assert.EndsWith("Try again in 1800 seconds.", first.Message);

        var blocked = Network();
        var next = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(blocked)));
        Assert.Equal(TimeSpan.FromMinutes(30), next.RetryAfter);
        Assert.Empty(blocked.Requests);
    }

    [Fact]
    public async Task A_429_without_retry_after_waits_for_the_servers_full_hour_not_this_machines()
    {
        // This machine's clock is two seconds fast: it says 13:00:00 when the server says
        // 12:59:58. By the local clock the next full hour would be 14:00, a whole hour too long.
        _now = Start.AddMinutes(30);
        var limited = RateLimited(retryAfter: null);
        limited.Headers.Date = _now.AddSeconds(-2);

        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(new FakeHandler(limited))));

        Assert.Equal(TimeSpan.FromSeconds(2), ex.RetryAfter);
    }

    [Fact]
    public async Task A_429_without_retry_after_reports_a_longer_wait_that_is_already_written_down()
    {
        // Two requests are under way together. The other process is told to wait an hour, and
        // then this one gets a 429 that gives no time. Its error must give the hour, not the
        // 30 minutes to the next full hour: the gate refuses everything for the longer one.
        var network = new NetworkThat(async () =>
        {
            await Send(GateWithFrozenClock(RateLimitedNetwork("3600")));
            return RateLimited(retryAfter: null);
        });

        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(GateWithFrozenClock(network)));

        Assert.Equal(TimeSpan.FromSeconds(3600), ex.RetryAfter);
    }

    [Fact]
    public async Task A_retry_after_date_in_the_far_future_is_cut_to_a_day_too()
    {
        // Added to the present time, the length of this wait would be past the last date there is.
        var limited = RateLimited("Fri, 31 Dec 9999 23:59:59 GMT");
        limited.Headers.Date = Start.AddSeconds(-10);
        await Send(Gate(new FakeHandler(limited)));

        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(Network())));

        Assert.Equal(TimeSpan.FromHours(24), ex.RetryAfter);
    }

    [Fact]
    public async Task A_429_is_written_down_even_when_the_command_was_cancelled_meanwhile()
    {
        // While the request is under way another program takes the state file for a moment,
        // and Ctrl+C arrives. The 429 that comes back must still reach the other processes,
        // so the gate must keep trying for the file although its own command was cancelled.
        using var cancel = new CancellationTokenSource();
        var network = new NetworkThat(() =>
        {
            var other = new FileStream(StateFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            cancel.Cancel();
            _ = Task.Delay(50).ContinueWith(_ => other.Dispose());
            return Task.FromResult(RateLimited("120"));
        });

        var response = await Send(GateWithFrozenClock(network), cancel.Token);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(Network())));
        Assert.Equal(TimeSpan.FromSeconds(120), ex.RetryAfter);
    }

    [Theory]
    [InlineData("600", "60")] // the later 429 asks for less: it must not shorten the wait
    [InlineData("60", "600")] // the later 429 asks for more: it must lengthen the wait
    public async Task Of_two_overlapping_429s_the_longer_wait_is_kept(string others, string own)
    {
        // Two requests are under way together. The other process gets its answer first.
        var network = new NetworkThat(async () =>
        {
            await Send(GateWithFrozenClock(RateLimitedNetwork(others)));
            return RateLimited(own);
        });
        await Send(GateWithFrozenClock(network));

        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(Network())));
        Assert.Equal(TimeSpan.FromSeconds(600), ex.RetryAfter);
    }

    [Fact]
    public async Task A_wait_longer_than_a_day_is_cut_to_a_day()
    {
        await Send(Gate(RateLimitedNetwork("31536000"))); // a year

        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(Gate(Network())));

        Assert.Equal(TimeSpan.FromHours(24), ex.RetryAfter);
    }

    [Fact]
    public async Task A_back_off_left_over_from_before_the_clock_was_set_back_is_ignored()
    {
        await Send(Gate(RateLimitedNetwork("3600")));
        _now -= TimeSpan.FromDays(2); // the wait now seems to end in two days and an hour
        var network = Network();

        await Send(Gate(network));

        Assert.Single(network.Requests);
    }

    [Fact]
    public async Task A_429_that_cannot_be_written_down_is_still_passed_on()
    {
        // Another program takes the state file while the request is under way and keeps it.
        FileStream? other = null;
        var network = new NetworkThat(() =>
        {
            other = new FileStream(StateFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return Task.FromResult(RateLimited("120"));
        });
        var gate = new RequestGate(network, StateFile, () => _now, (_, _) => Task.CompletedTask)
        {
            LockTimeout = TimeSpan.FromMilliseconds(100),
        };

        try
        {
            var response = await Send(gate);

            Assert.NotNull(other);
            Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode); // Core still reports the rate limit
        }
        finally
        {
            other?.Dispose();
        }
    }

    [Fact]
    public async Task A_request_that_waited_checks_again_for_a_429_before_it_is_sent()
    {
        await Send(Gate(Network()));
        var waiting = Network();

        // While the second request waits for its turn, another process is rate limited.
        var gate = new RequestGate(waiting, StateFile, () => _now, async (wait, _) =>
        {
            _now += wait;
            await Send(GateWithFrozenClock(RateLimitedNetwork("120")));
        });

        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(gate));

        Assert.Empty(waiting.Requests);
        Assert.Contains("HTTP 429", ex.Message);
    }

    [Fact]
    public async Task Cancelling_while_waiting_for_a_turn_sends_nothing_and_keeps_the_turn_counted()
    {
        await Send(Gate(Network()));
        var network = Network();
        using var cancel = new CancellationTokenSource();

        // Ctrl+C arrives during the wait. The wait must end with it, which it only does if
        // the gate hands its cancellation token on.
        var gate = new RequestGate(network, StateFile, () => _now, (_, token) =>
        {
            cancel.Cancel();
            return Task.Delay(Timeout.Infinite, token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Send(gate, cancel.Token));

        Assert.Empty(network.Requests);
        Assert.Equal(2, RequestStarts().Count);
    }

    [Fact]
    public async Task A_queue_longer_than_the_longest_wait_is_refused()
    {
        // The clock stands still, so every request queues one second behind the last:
        // the first leaves at once and ten more wait 1 to 10 seconds.
        var network = Network(12);
        var gate = GateWithFrozenClock(network);
        for (var i = 0; i < 11; i++)
        {
            await Send(gate);
        }

        var ex = await Assert.ThrowsAsync<ThrottledException>(() => Send(gate));

        Assert.Equal(11, network.Requests.Count);
        Assert.Contains("waiting for their turn", ex.Message);
        // By then every request in the queue has started.
        Assert.Equal(TimeSpan.FromSeconds(11), ex.RetryAfter);
        Assert.EndsWith("Try again in 11 seconds.", ex.Message);
    }

    [Fact]
    public async Task Processes_that_start_together_never_get_the_same_turn()
    {
        // Ten gates race for the real file lock. The clock stands still, so each must end up
        // one second behind another, whatever order they got the file in.
        var sends = Enumerable.Range(0, 10)
            .Select(_ => Task.Run(() => Send(GateWithFrozenClock(Network()))))
            .ToArray();

        await Task.WhenAll(sends);

        var expected = Enumerable.Range(0, 10).Select(i => Start + TimeSpan.FromSeconds(i));
        Assert.Equal(expected, RequestStarts().Order());
    }

    [Fact]
    public async Task Nobody_else_can_open_the_state_file_during_a_turn()
    {
        // The race above could pass by luck. This cannot: the gate reads the clock while it
        // holds the file, so the clock is a place to try the lock from.
        var tried = false;
        var gate = new RequestGate(
            Network(),
            StateFile,
            () =>
            {
                Assert.Throws<IOException>(() => new FileStream(StateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                tried = true;
                return _now;
            },
            (_, _) => Task.CompletedTask);

        await Send(gate);

        Assert.True(tried);
    }

    [Fact]
    public async Task A_state_that_gets_shorter_leaves_nothing_of_the_longer_one_behind()
    {
        var gate = Gate(Network(5));
        for (var i = 0; i < 5; i++)
        {
            await Send(gate);
        }

        // Two hours on, all five times are dropped and one is written. If the rest of the old
        // text stayed in the file it would be unreadable, and the gate would forget everything.
        _now += TimeSpan.FromHours(2);
        var later = _now;
        await Send(Gate(Network()));
        Assert.Equal([later], RequestStarts());

        _waits.Clear();
        await Send(Gate(Network()));
        Assert.Equal([TimeSpan.FromSeconds(1)], _waits); // the state is still in force
    }

    [Fact]
    public async Task An_unreadable_state_file_counts_as_no_state_and_is_replaced()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(StateFile, """{"requestStarts": ["2027-01-""");
        var network = Network();

        await Send(Gate(network));

        Assert.Single(network.Requests);
        Assert.Equal([Start], RequestStarts());
    }

    [Fact]
    public async Task A_time_left_over_from_before_the_clock_was_set_back_is_dropped()
    {
        await Send(Gate(Network()));
        _now -= TimeSpan.FromHours(2);
        var network = Network();

        await Send(Gate(network));

        Assert.Empty(_waits); // it did not wait two hours for a turn after the old entry
        Assert.Single(network.Requests);
        Assert.Equal([Start - TimeSpan.FromHours(2)], RequestStarts());
    }

    [Fact]
    public async Task A_state_file_that_stays_locked_is_an_error_and_nothing_is_sent()
    {
        Directory.CreateDirectory(_folder);
        var network = Network();
        var gate = new RequestGate(network, StateFile, () => _now, (_, _) => Task.CompletedTask)
        {
            LockTimeout = TimeSpan.FromMilliseconds(100),
        };

        using (new FileStream(StateFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var ex = await Assert.ThrowsAsync<ThrottleStateException>(() => Send(gate));
            Assert.Contains("This request was not sent.", ex.Message);
        }

        Assert.Empty(network.Requests);
    }

    [Fact]
    public async Task A_state_file_that_is_locked_for_a_moment_is_waited_for()
    {
        Directory.CreateDirectory(_folder);
        var network = Network();
        var other = new FileStream(StateFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var send = Send(Gate(network));
        await Task.Delay(100);
        other.Dispose();
        await send;

        Assert.Single(network.Requests);
    }

    [Fact]
    public async Task A_state_file_path_that_is_not_absolute_is_an_error_and_nothing_is_sent()
    {
        // What the host passes when the user's profile folder cannot be found.
        var network = Network();
        var gate = new RequestGate(
            network, Path.Combine(".nexus-lookup", "throttle.json"), () => _now, (_, _) => Task.CompletedTask);

        await Assert.ThrowsAsync<ThrottleStateException>(() => Send(gate));

        Assert.Empty(network.Requests);
        Assert.False(Directory.Exists(".nexus-lookup"));
    }

    [Fact]
    public async Task The_longest_delay_covers_the_wait_and_every_turn_at_the_file()
    {
        // The host adds LongestDelay to its timeout, so it must cover every turn at the state
        // file a request can take. The gate reads the clock once per turn, so on the longest
        // path (a wait for a turn, then a 429) the clock reads count the turns.
        await Send(Gate(Network()));
        var turns = 0;
        var gate = new RequestGate(
            RateLimitedNetwork("120"),
            StateFile,
            () =>
            {
                turns++;
                return _now;
            },
            (_, _) => Task.CompletedTask)
        {
            LockTimeout = TimeSpan.FromSeconds(2),
        };

        await Send(gate);

        Assert.Equal(3, turns);
        Assert.Equal(RequestGate.MaxWait + (gate.LockTimeout * turns), gate.LongestDelay);
    }
}
