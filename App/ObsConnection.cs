using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SeatControl;

internal enum ObsAction { Toggle, Mute, Unmute, PushToTalk }
internal sealed record ObsBinding(JoystickButton Button, string Source, ObsAction Action)
{
    public static string Caption(ObsAction action) => action switch
    {
        ObsAction.Mute => "Stumm", ObsAction.Unmute => "Ton an",
        ObsAction.PushToTalk => "Halten (Push-to-Talk)", _ => "Umschalten"
    };

    public override string ToString() => $"{Button.Caption} › {Source} · {Caption(Action)}";
}

internal sealed class ObsSettings
{
    public bool Enabled { get; set; }
    public int Port { get; set; } = 4455;
    public string PasswordProtected { get; set; } = "";
    public List<ObsBinding> Bindings { get; set; } = [];

    public static bool Conflicts(ObsBinding a, ObsBinding b) => a.Source == b.Source &&
        (a.Action == ObsAction.PushToTalk) != (b.Action == ObsAction.PushToTalk);

    public void Normalize()
    {
        if (Port is < 1 or > 65535) Port = 4455;
        PasswordProtected ??= "";
        var valid = new List<ObsBinding>();
        foreach (var binding in Bindings ?? [])
            if (binding?.Button != null && !string.IsNullOrWhiteSpace(binding.Button.Device) &&
                binding.Button.Report is >= 0 and <= 255 && binding.Button.Usage is > 0 and <= 65535 &&
                !string.IsNullOrWhiteSpace(binding.Source) && Enum.IsDefined(binding.Action) &&
                !valid.Any(v => v.Button.Matches(binding.Button) || Conflicts(v, binding)))
                valid.Add(binding);
        Bindings = valid;
        if (Bindings.Count == 0) Enabled = false;
    }
}

internal sealed class ObsRequestException(string message, int code) : Exception(message)
{
    public int Code { get; } = code;
}

// OBS WebSocket 5.x JSON protocol; only localhost, no passwords sent in plain text.
// A connection can execute many sequential requests.
internal sealed class ObsConnection : IObsMuteSession
{
    private readonly ClientWebSocket socket = new();

    public static string Authentication(string password, string salt, string challenge)
    {
        static string Hash(string value) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        return Hash(Hash(password + salt) + challenge);
    }

    public static async Task<ObsConnection> OpenAsync(int port, string password, CancellationToken token)
    {
        var obs = new ObsConnection();
        obs.socket.Options.Proxy = null; // Do not route localhost credentials through a proxy.
        try
        {
            await obs.socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), token).ConfigureAwait(false);
            var hello = await obs.ReceiveAsync(token).ConfigureAwait(false);
            if (hello.GetProperty("op").GetInt32() != 0) throw new InvalidDataException("OBS Hello fehlt (WebSocket 5 erforderlich).");
            var data = hello.GetProperty("d");
            var identify = new Dictionary<string, object> { ["rpcVersion"] = 1, ["eventSubscriptions"] = 0 };
            if (data.TryGetProperty("authentication", out var auth))
                identify["authentication"] = Authentication(password, auth.GetProperty("salt").GetString()!,
                    auth.GetProperty("challenge").GetString()!);
            await obs.SendAsync(1, identify, token).ConfigureAwait(false);
            var result = await obs.ReceiveAsync(token).ConfigureAwait(false);
            if (result.GetProperty("op").GetInt32() != 2)
                throw new InvalidDataException("OBS-Anmeldung fehlgeschlagen.");
            return obs;
        }
        catch { obs.Dispose(); throw; }
    }

    private async Task SendAsync(int op, object data, CancellationToken token)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new { op, d = data });
        await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token).ConfigureAwait(false);
    }

    private async Task<JsonElement> ReceiveAsync(CancellationToken token)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(chunk), token).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new IOException($"OBS hat die Verbindung beendet ({result.CloseStatus}). Prüfe Port und Kennwort.");
            if (result.MessageType != WebSocketMessageType.Text || buffer.Length + result.Count > 4_194_304)
                throw new InvalidDataException("Ungültige OBS-Antwort.");
            buffer.Write(chunk, 0, result.Count);
        } while (!result.EndOfMessage);
        using var document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }

    public async Task<JsonElement> RequestAsync(string type, object? data, CancellationToken token)
    {
        string id = Guid.NewGuid().ToString("N");
        await SendAsync(6, new { requestType = type, requestId = id, requestData = data ?? new { } }, token).ConfigureAwait(false);
        while (true)
        {
            var message = await ReceiveAsync(token).ConfigureAwait(false);
            if (message.GetProperty("op").GetInt32() != 7) continue;
            var body = message.GetProperty("d");
            if (body.GetProperty("requestId").GetString() != id) continue;
            var status = body.GetProperty("requestStatus");
            if (!status.GetProperty("result").GetBoolean())
                throw new ObsRequestException(status.TryGetProperty("comment", out var comment) ?
                    comment.GetString() ?? type : type, status.GetProperty("code").GetInt32());
            return body.TryGetProperty("responseData", out var response) ? response : default;
        }
    }

    public async Task<string[]> AudioSourcesAsync(CancellationToken token)
    {
        var list = await RequestAsync("GetInputList", null, token).ConfigureAwait(false);
        var names = list.GetProperty("inputs").EnumerateArray()
            .Select(i => i.GetProperty("inputName").GetString()).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var special = await RequestAsync("GetSpecialInputs", null, token).ConfigureAwait(false);
        foreach (var item in special.EnumerateObject())
            if (item.Value.ValueKind == JsonValueKind.String && item.Value.GetString() is { Length: > 0 } name) names.Add(name);
        var audio = new List<string>();
        foreach (string name in names.Order(StringComparer.CurrentCultureIgnoreCase))
        {
            try
            {
                await RequestAsync("GetInputMute", new { inputName = name }, token).ConfigureAwait(false);
                audio.Add(name);
            }
            catch (ObsRequestException e) when (e.Code is 604 or 600 or 602) { /* non-audio or removed input */ }
        }
        return audio.ToArray();
    }

    public async Task<bool> ExecuteAsync(ObsBinding binding, CancellationToken token)
    {
        string inputName = binding.Source;
        if (binding.Action == ObsAction.Toggle)
        {
            var response = await RequestAsync("ToggleInputMute", new { inputName }, token).ConfigureAwait(false);
            return response.GetProperty("inputMuted").GetBoolean();
        }
        if (binding.Action == ObsAction.PushToTalk) throw new InvalidOperationException("Push-to-Talk requires press/release state.");
        bool inputMuted = binding.Action == ObsAction.Mute;
        await SetMuteAsync(inputName, inputMuted, token).ConfigureAwait(false);
        return inputMuted;
    }

    public async Task SetMuteAsync(string inputName, bool inputMuted, CancellationToken token) =>
        await RequestAsync("SetInputMute", new { inputName, inputMuted }, token).ConfigureAwait(false);

    public void Dispose() => socket.Dispose();
}
