using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SeatControl;

internal static class ObsTests
{
    internal static void Run(string folder, Action<bool, string> check)
    {
        var edges = new ButtonEdges();
        check(edges.Update(0, [1]).Length == 0 && edges.Update(0, [1]).Length == 0,
            "held button at device arrival never activates");
        check(edges.Update(0, []).SequenceEqual([new ButtonTransition(1, false)]) &&
            edges.Update(0, [1, 80]).SequenceEqual([new ButtonTransition(1, true), new ButtonTransition(80, true)]),
            "press and release edges include usages above 32");
        check(edges.Update(7, [1]).Length == 0 && edges.Update(0, [1, 80]).Length == 0,
            "independent report baselines prevent repeated key events");
        check(edges.Update(0, []).SequenceEqual([new ButtonTransition(1, false), new ButtonTransition(80, false)]) &&
            edges.Update(0, [80]).SequenceEqual([new ButtonTransition(80, true)]),
            "release and second press each fire once");
        check(edges.ReleaseAll().OrderBy(x => x.Report).SequenceEqual([(0, 80), (7, 1)]) &&
            edges.ReleaseAll().Length == 0, "disconnect releases all held buttons in all report IDs");

        var button = new JoystickButton(@"\\?\HID#VID_1234&PID_5678#DeviceA", 0, 80);
        check(button.Matches(button with { Device = button.Device.ToLowerInvariant() }) &&
            !button.Matches(button with { Device = button.Device + "B" }) &&
            !button.Matches(button with { Report = 1 }), "device path and report isolate identical button numbers");

        var settings = DashboardSettings.Load(folder);
        check(!settings.Obs.Enabled && settings.Obs.Port == 4455, "OBS defaults off with standard port");
        string ciphertext = ObsPassword.Protect("test-password");
        check(ciphertext != "test-password" && ObsPassword.Unprotect(ciphertext) == "test-password" &&
            ObsPassword.Unprotect(ObsPassword.Protect("")) == "", "DPAPI current-user password roundtrip");
        var binding = new ObsBinding(button, "Jabra Speaker", ObsAction.Toggle);
        settings.Obs = new ObsSettings { Enabled = true, Port = 4460, PasswordProtected = ciphertext,
            Bindings = [binding, binding with { Source = "Duplicate" }] };
        settings.Save(folder);
        var restored = DashboardSettings.Load(folder).Obs;
        check(restored.Enabled && restored.Port == 4460 && restored.PasswordProtected == ciphertext &&
            restored.Bindings.SequenceEqual([binding]) &&
            !File.ReadAllText(Path.Combine(folder, "Status", "layout.json")).Contains("test-password"),
            "OBS mappings persist, duplicates removed and password not stored in plain text");
        settings.Obs = new(); settings.Save(folder);

        check(ObsConnection.Authentication("test-password", "abc", "xyz") ==
            "SvhmwXNzO06U7yAKtf/rUiyo1JxDr4kvOrzNwF7knJM=", "OBS challenge-response known SHA256 vector");
        // Exercise the real network client against a local, dependency-free WebSocket peer.
        Protocol(binding, check).GetAwaiter().GetResult();
        HoldBehavior(binding with { Action = ObsAction.PushToTalk }, check).GetAwaiter().GetResult();
        check(ObsSettings.Conflicts(binding, binding with { Action = ObsAction.PushToTalk }) &&
            !ObsSettings.Conflicts(binding, binding with { Action = ObsAction.PushToTalk, Source = "Other" }),
            "PTT rejects conflicting actions on same audio source");

        using var form = new MainWindow(folder, monitor: false);
        form.Show();
        check(form.Controls.OfType<Button>().Any(b => b.Text == "OBS" && b.Visible),
            "OBS settings button is visible");
        form.Close();
    }

    private sealed record PendingMute(string Source, bool Muted, TaskCompletionSource Ack);

    private sealed class TestMuteSession(System.Threading.Channels.Channel<PendingMute> requests) : IObsMuteSession
    {
        public async Task SetMuteAsync(string source, bool muted, CancellationToken token)
        {
            var ack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await requests.Writer.WriteAsync(new PendingMute(source, muted, ack), token).ConfigureAwait(false);
            await ack.Task.WaitAsync(token).ConfigureAwait(false);
        }
        public void Dispose() { }
    }

    private static async Task HoldBehavior(ObsBinding binding, Action<bool, string> check)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var queue = System.Threading.Channels.Channel.CreateUnbounded<PendingMute>();
        int connections = 0;
        var second = binding with { Button = binding.Button with { Usage = 81 } };
        var controller = new ObsHoldController([binding, second], _ =>
        {
            Interlocked.Increment(ref connections);
            return Task.FromResult<IObsMuteSession>(new TestMuteSession(queue));
        }, _ => { });

        async Task<PendingMute> Next() => await queue.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
        try
        {
            var initial = await Next().ConfigureAwait(false);
            check(initial.Source == binding.Source && initial.Muted, "PTT starts muted before any press");
            initial.Ack.SetResult();

            controller.ButtonChanged(binding.Button, true);
            var down = await Next().ConfigureAwait(false);
            check(!down.Muted, "PTT press explicitly unmutes");
            // Release before the first OBS command even receives an acknowledgement.
            controller.ButtonChanged(binding.Button, false);
            down.Ack.SetResult();
            var up = await Next().ConfigureAwait(false);
            check(up.Muted, "PTT release during in-flight unmute is not lost");
            up.Ack.SetResult();

            controller.ButtonChanged(binding.Button, true);
            var held = await Next().ConfigureAwait(false);
            check(!held.Muted, "PTT second press unmutes again");
            controller.ButtonChanged(second.Button, true);
            controller.ButtonChanged(binding.Button, false);
            held.Ack.SetResult();
            await Task.Delay(80, timeout.Token).ConfigureAwait(false);
            check(!queue.Reader.TryRead(out _), "second held binding keeps the same source open");
            controller.ButtonChanged(second.Button, false);
            var release = await Next().ConfigureAwait(false);
            check(release.Muted, "last release mutes shared source");

            // Simulate transport breaking after the mute was requested. The next
            // session must retry the *current* muted state, never replay the press.
            release.Ack.SetException(new IOException("test disconnect"));
            var retry = await Next().ConfigureAwait(false);
            check(retry.Muted && Volatile.Read(ref connections) >= 2, "PTT reconnect reapplies current mute state");
            retry.Ack.SetResult();

            controller.ButtonChanged(binding.Button, true);
            var finalPress = await Next().ConfigureAwait(false);
            check(!finalPress.Muted, "reconnected PTT accepts next press");
            var stopping = controller.StopAsync();
            finalPress.Ack.SetResult();
            var finalMute = await Next().ConfigureAwait(false);
            check(finalMute.Muted, "closing while held explicitly mutes");
            finalMute.Ack.SetResult();
            check(await stopping.ConfigureAwait(false), "shutdown waits for confirmed mute");
        }
        finally { await controller.StopAsync().ConfigureAwait(false); }
    }

    private static async Task Protocol(ObsBinding binding, Action<bool, string> check)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = timeout.Token;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var server = Serve(listener, token);
            using var client = await ObsConnection.OpenAsync(((IPEndPoint)listener.LocalEndpoint).Port,
                "test-password", token).ConfigureAwait(false);
            check((await client.AudioSourcesAsync(token).ConfigureAwait(false)).SequenceEqual(["Jabra Speaker", "Mic/Aux"]),
                "OBS discovery includes special inputs and excludes non-audio sources");
            check(await client.ExecuteAsync(binding, token).ConfigureAwait(false), "OBS toggle returns actual muted state");
            check(!await client.ExecuteAsync(binding with { Action = ObsAction.Unmute }, token).ConfigureAwait(false),
                "OBS explicit unmute requests false");
            await client.SetMuteAsync(binding.Source, true, token).ConfigureAwait(false);
            check(true, "OBS explicit mute request acknowledged");
            await server.ConfigureAwait(false);
        }
        finally { listener.Stop(); }
    }

    private static async Task Serve(TcpListener listener, CancellationToken token)
    {
        using var tcp = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
        using var stream = tcp.GetStream();
        string? key = null;
        using (var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true))
        {
            while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { Length: > 0 } line)
                if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))
                    key = line.Split(':', 2)[1].Trim();
        }
        if (key == null) throw new InvalidDataException("Missing WebSocket key");
        string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\n" +
            "Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n"), token).ConfigureAwait(false);
        using var ws = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null, keepAliveInterval: Timeout.InfiniteTimeSpan);
        async Task Reply(int op, object data) => await ws.SendAsync(
            new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(new { op, d = data })),
            WebSocketMessageType.Text, true, token).ConfigureAwait(false);
        async Task<JsonElement> Read()
        {
            using var bytes = new MemoryStream();
            var buffer = new byte[4096];
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token).ConfigureAwait(false);
                if (result.MessageType != WebSocketMessageType.Text) throw new InvalidDataException("Expected text");
                bytes.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);
            using var json = JsonDocument.Parse(bytes.ToArray());
            return json.RootElement.Clone();
        }
        await Reply(0, new { rpcVersion = 1, authentication = new { salt = "abc", challenge = "xyz" } });
        var identify = await Read().ConfigureAwait(false);
        if (identify.GetProperty("op").GetInt32() != 1 ||
            identify.GetProperty("d").GetProperty("authentication").GetString() != "SvhmwXNzO06U7yAKtf/rUiyo1JxDr4kvOrzNwF7knJM=")
            throw new InvalidDataException("OBS auth mismatch");
        await Reply(2, new { negotiatedRpcVersion = 1 });
        int toggles = 0, sets = 0;
        while (sets < 2)
        {
            var request = await Read().ConfigureAwait(false);
            if (request.GetProperty("op").GetInt32() != 6) throw new InvalidDataException("Expected OBS request");
            var d = request.GetProperty("d");
            string? type = d.GetProperty("requestType").GetString();
            var args = d.GetProperty("requestData");
            object? response = null;
            int code = 100;
            switch (type)
            {
                case "GetInputList":
                    response = new { inputs = new[] { new { inputName = "Jabra Speaker" }, new { inputName = "Video" } } };
                    break;
                case "GetSpecialInputs": response = new { mic1 = "Mic/Aux" }; break;
                case "GetInputMute":
                    if (args.GetProperty("inputName").GetString() == "Video") code = 604;
                    else response = new { inputMuted = false };
                    break;
                case "ToggleInputMute":
                    if (args.GetProperty("inputName").GetString() != "Jabra Speaker")
                        throw new InvalidDataException("Wrong target for toggle");
                    toggles++;
                    response = new { inputMuted = true };
                    break;
                case "SetInputMute":
                    if (args.GetProperty("inputName").GetString() != "Jabra Speaker" ||
                        args.GetProperty("inputMuted").GetBoolean() != (sets == 1) || toggles != 1)
                        throw new InvalidDataException("Wrong target, mute value or duplicate toggle");
                    sets++;
                    break;
                default: throw new InvalidDataException("Unexpected request type " + type);
            }
            await Reply(7, new { requestId = d.GetProperty("requestId").GetString(), requestType = type,
                requestStatus = new { result = code == 100, code }, responseData = response });
        }
    }
}
