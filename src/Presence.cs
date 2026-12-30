using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;

sealed record Track(string Title, string Artist, bool Playing, long Start, long End, string? Cover,
    string? TrackUrl = null, string? ArtistUrl = null);

sealed class Presence : IDisposable
{
    internal const int LyricWindowMs = 4050;
    internal const int TextLimit = 128;
    const string AppId = "1587525151602376898";
    readonly JsonSerializerOptions options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    NamedPipeClientStream? pipe;
    Track? sent;
    string? sentLyric;
    DateTime lastUpdate;
    readonly Queue<DateTime> updates = new();

    async Task Send(int opcode, object data, CancellationToken ct)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(data, options);
        var header = new byte[8];
        BitConverter.TryWriteBytes(header, opcode);
        BitConverter.TryWriteBytes(header.AsSpan(4), bytes.Length);
        await pipe!.WriteAsync(header, ct);
        await pipe.WriteAsync(bytes, ct);
    }

    async Task<JsonElement> Read(CancellationToken ct)
    {
        var header = new byte[8];
        await pipe!.ReadExactlyAsync(header, ct);
        int size = BitConverter.ToInt32(header, 4);
        if (size is < 1 or > 1048576) throw new IOException();
        var data = new byte[size];
        await pipe.ReadExactlyAsync(data, ct);
        if (BitConverter.ToInt32(header) != 1) throw new IOException();
        return JsonSerializer.Deserialize<JsonElement>(data);
    }

    async Task Connect(CancellationToken ct)
    {
        for (int i = 0; i < 10; i++)
        {
            pipe = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await pipe.ConnectAsync(90, ct); }
            catch (TimeoutException) { Dispose(); continue; }
            await Send(0, new { v = 1, client_id = AppId }, ct);
            if ((await Read(ct)).GetProperty("evt").GetString() == "READY") return;
            Dispose();
        }
        throw new IOException("Open Discord desktop");
    }

    static string Limit(string value)
    {
        value = DisplayText.Mask(value);
        if (value.Length <= TextLimit) return value;
        int length = char.IsHighSurrogate(value[TextLimit - 2]) ? TextLimit - 2 : TextLimit - 1;
        return value[..length] + "…";
    }

    public async Task Update(Track? track, CancellationToken ct, string? lyric = null)
    {
        // Never publish a card that would fall back to Discord's application icon.
        if (string.IsNullOrWhiteSpace(track?.Cover)) track = null;
        if (pipe is null && track is null) return;
        if (pipe is null) await Connect(ct);
        var now = DateTime.UtcNow;
        var elapsed = now - lastUpdate;
        if (track == sent && (elapsed < TimeSpan.FromMilliseconds(LyricWindowMs) ||
            (lyric == sentLyric && elapsed < TimeSpan.FromSeconds(45)))) return;
        while (updates.TryPeek(out var oldest) && now - oldest >= TimeSpan.FromSeconds(20))
            updates.Dequeue();
        if (track != null && updates.Count >= 5) return;
        if (track is null) lyric = null;
        // Discord flattens line breaks in state. Its desktop card displays the
        // artwork caption on a separate row beneath the state text.
        var lines = lyric?.Split('\n', 2);
        var currentLine = lines is null ? null : "> " + lines[0];
        var nextLine = lines is { Length: 2 } ? lines[1] : null;
        object? activity = track is null ? null : new
        {
            type = 2,
            details = Limit(lyric is null ? track.Title : track.Title + "  ·  " + track.Artist),
            state = Limit(currentLine ?? (track.Playing ? track.Artist : "Last played  ·  " + track.Artist)),
            buttons = new[]
            {
                new { label = "Open in Spotify", url = track.TrackUrl ?? "https://open.spotify.com/search/" + Uri.EscapeDataString(track.Title + " " + track.Artist) },
                new { label = "View artist", url = track.ArtistUrl ?? "https://open.spotify.com/search/" + Uri.EscapeDataString(track.Artist) }
            },
            timestamps = track.Playing && track.End > track.Start ? new { start = track.Start, end = track.End } : null,
            assets = new
            {
                large_image = track.Cover,
                large_text = Limit(nextLine ?? (track.Playing ? "Playing on Spotify" : "Last played on Spotify"))
            },
            instance = false
        };
        string nonce = Guid.NewGuid().ToString();
        updates.Enqueue(now);
        // Discord needs an explicit JSON null to clear the card.
        await Send(1, new { cmd = "SET_ACTIVITY", nonce, args = new { pid = Environment.ProcessId, activity = activity ?? JsonSerializer.SerializeToElement<object?>(null) } }, ct);
        while (true)
        {
            var reply = await Read(ct);
            if (!reply.TryGetProperty("nonce", out var id) || id.GetString() != nonce) continue;
            if (reply.TryGetProperty("evt", out var evt) && evt.GetString() == "ERROR")
                throw new IOException("Discord rejected the activity");
            break;
        }
        sent = track;
        sentLyric = lyric;
        lastUpdate = now;
    }

    public void Dispose()
    {
        pipe?.Dispose();
        pipe = null;
        sent = null;
    }
}
