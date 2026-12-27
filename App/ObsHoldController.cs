namespace SeatControl;

internal interface IObsMuteSession : IDisposable
{
    Task SetMuteAsync(string inputName, bool inputMuted, CancellationToken token);
}

// One state machine per active configuration. State is explicit (never a toggle).
// The worker serializes requests on a warm connection. In particular, a release
// arriving during an unmute request is never discarded by a busy flag.
internal sealed class ObsHoldController
{
    private readonly object gate = new();
    private readonly ObsBinding[] bindings;
    private readonly bool[] held;
    private readonly string[] sources;
    private readonly Func<CancellationToken, Task<IObsMuteSession>> open;
    private readonly Action<string> publish;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim signal = new(0, 1);
    private readonly Task<bool> worker;
    private bool stopping;

    public ObsHoldController(IEnumerable<ObsBinding> bindings, Func<CancellationToken, Task<IObsMuteSession>> open,
        Action<string> publish)
    {
        this.bindings = bindings.Where(b => b.Action == ObsAction.PushToTalk).ToArray();
        if (this.bindings.Length == 0) throw new ArgumentException("Push-to-Talk mapping required.", nameof(bindings));
        held = new bool[this.bindings.Length];
        sources = this.bindings.Select(b => b.Source).Distinct(StringComparer.Ordinal).ToArray();
        this.open = open;
        this.publish = publish;
        worker = Task.Run(RunAsync);
    }

    public void ButtonChanged(JoystickButton button, bool pressed)
    {
        lock (gate)
        {
            if (stopping) return;
            int index = Array.FindIndex(bindings, b => b.Button.Matches(button));
            if (index < 0 || held[index] == pressed) return;
            held[index] = pressed;
            Wake();
        }
    }

    // Stop taking input and request a final mute for every PTT source.
    // The returned result is false if OBS never acknowledges the safe state.
    public Task<bool> StopAsync()
    {
        lock (gate)
        {
            if (!stopping)
            {
                stopping = true;
                Array.Clear(held);
                lifetime.CancelAfter(TimeSpan.FromSeconds(4));
                Wake();
            }
            return worker;
        }
    }

    private void Wake()
    {
        // Called under gate; coalesce notifications, never permanently lose state.
        if (signal.CurrentCount == 0) signal.Release();
    }

    private bool DesiredMute(string source)
    {
        lock (gate)
            return !bindings.Where((b, i) => held[i] && b.Source == source).Any();
    }

    private bool Settled(Dictionary<string, bool> confirmed) =>
        sources.All(s => confirmed.TryGetValue(s, out bool muted) && muted == DesiredMute(s));

    private async Task<bool> RunAsync()
    {
        var token = lifetime.Token;
        IObsMuteSession? session = null;
        var confirmed = new Dictionary<string, bool>(StringComparer.Ordinal);
        var reported = new Dictionary<string, bool>(StringComparer.Ordinal);
        string? lastError = null;
        bool finalizing = false;
        void ReportError(Exception e)
        {
            string message = "PTT: OBS-Verbindung/Quelle prüfen – " +
                (e is OperationCanceledException ? "Zeitüberschreitung" : e.Message);
            if (message != lastError) publish(message);
            lastError = message;
        }
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                lock (gate)
                    if (stopping && !finalizing) { confirmed.Clear(); finalizing = true; }
                bool failed = false;
                try
                {
                    if (session == null)
                    {
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                        timeout.CancelAfter(TimeSpan.FromSeconds(2));
                        session = await open(timeout.Token).ConfigureAwait(false);
                    }

                    // Prefer closing a live channel before opening another one.
                    foreach (string source in sources.OrderByDescending(DesiredMute))
                    {
                        bool mute = DesiredMute(source);
                        if (confirmed.TryGetValue(source, out bool old) && old == mute) continue;
                        try
                        {
                            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                            timeout.CancelAfter(TimeSpan.FromSeconds(2));
                            await session.SetMuteAsync(source, mute, timeout.Token).ConfigureAwait(false);
                            confirmed[source] = mute;
                            if (!reported.TryGetValue(source, out bool prior) || prior != mute)
                            {
                                reported[source] = mute;
                                publish($"{source}: {(mute ? "stumm" : "Ton an (PTT)")}");
                            }
                        }
                        catch (ObsRequestException e)
                        {
                            // One missing/renamed source must not prevent muting other sources.
                            confirmed.Remove(source);
                            reported.Remove(source);
                            failed = true;
                            ReportError(e);
                        }
                    }
                }
                catch (Exception e) when (!token.IsCancellationRequested)
                {
                    session?.Dispose();
                    session = null;
                    confirmed.Clear();
                    reported.Clear();
                    failed = true;
                    ReportError(e);
                }

                bool settled;
                lock (gate)
                {
                    settled = Settled(confirmed);
                    if (stopping && settled && finalizing) return true;
                    if (stopping && !finalizing) continue;
                }
                // A release may have arrived while OBS processed a press. Reconcile
                // immediately instead of waiting for a timer or another key event.
                if (!failed && !settled) continue;
                if (!failed && lastError != null)
                {
                    lastError = null;
                    publish("PTT: OBS wieder verbunden; gewünschte Zustände bestätigt.");
                }

                // Reassert periodically, including after an OBS restart or a manual
                // change in OBS. Requests that failed are retried without replaying
                // obsolete press/release transitions.
                bool signaled = await signal.WaitAsync(failed ? 300 : 2000, token).ConfigureAwait(false);
                if (!signaled) confirmed.Clear();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception e) { ReportError(e); return false; }
        finally
        {
            session?.Dispose();
            // The caller can still ask StopAsync after a worker fault. Under gate,
            // mark the worker stopped before disposing its wakeup resources.
            lock (gate)
            {
                stopping = true;
                lifetime.Dispose();
                signal.Dispose();
            }
        }
    }
}
