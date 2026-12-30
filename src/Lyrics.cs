using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

sealed class Lyrics
{
    static readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(6) };
    static readonly Regex timestamp = new(@"\[(\d{1,3}):([0-5]\d)(?:[.:](\d{1,3}))?\]");
    static readonly Regex offset = new(@"\[offset:([+-]?\d+)\]", RegexOptions.IgnoreCase);
    readonly List<(long Time, string Text)> lines = new();

    static Lyrics()
    {
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Nightwave/1.0 (Windows Discord Rich Presence)");
    }

    public static async Task<Lyrics?> Fetch(string title, string artist, string album, int seconds, CancellationToken ct)
    {
        if (seconds is < 1 or > 3600) return null;
        string query = "track_name=" + Uri.EscapeDataString(title)
            + "&artist_name=" + Uri.EscapeDataString(artist);
        string url = "https://lrclib.net/api/get?" + query + "&album_name=" + Uri.EscapeDataString(album)
            + "&duration=" + seconds.ToString(CultureInfo.InvariantCulture);
        using var response = await client.GetAsync(url, ct);
        if (response.StatusCode != System.Net.HttpStatusCode.NotFound)
        {
            response.EnsureSuccessStatusCode();
            using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var match = ReadMatch(result.RootElement, seconds);
            if (match != null) return match;
            if (result.RootElement.TryGetProperty("instrumental", out var instrumental) && instrumental.ValueKind == JsonValueKind.True)
                return null;
        }

        // Spotify and LRCLIB sometimes list featured artists in different fields.
        string baseTitle = Regex.Replace(title, @"\s*[\[(](?:feat\.?|ft\.?|with)\s+.*?[\])]$", "", RegexOptions.IgnoreCase);
        string mainArtist = artist.Split(',')[0].Trim();
        string search = "https://lrclib.net/api/search?track_name=" + Uri.EscapeDataString(baseTitle)
            + "&artist_name=" + Uri.EscapeDataString(mainArtist);
        using var results = JsonDocument.Parse(await client.GetStringAsync(search, ct));
        foreach (var record in results.RootElement.EnumerateArray())
        {
            var name = record.GetProperty("trackName").GetString() ?? "";
            var performer = record.GetProperty("artistName").GetString() ?? "";
            if (!name.Equals(title, StringComparison.OrdinalIgnoreCase) && !name.Equals(baseTitle, StringComparison.OrdinalIgnoreCase)) continue;
            if (!performer.Split(',')[0].Trim().Equals(mainArtist, StringComparison.OrdinalIgnoreCase)) continue;
            var match = ReadMatch(record, seconds);
            if (match != null) return match;
        }
        return null;
    }

    static Lyrics? ReadMatch(JsonElement record, int seconds)
    {
        if (!record.TryGetProperty("duration", out var length) || Math.Abs(length.GetDouble() - seconds) > 2 ||
            !record.TryGetProperty("syncedLyrics", out var synced) || synced.ValueKind != JsonValueKind.String)
            return null;
        var parsed = Parse(synced.GetString()!);
        return parsed.lines.Count > 0 ? parsed : null;
    }

    internal static Lyrics Parse(string text)
    {
        var lyrics = new Lyrics();
        int.TryParse(offset.Match(text).Groups[1].Value, out int shift);
        foreach (var row in text.Split('\n'))
        {
            var stamps = timestamp.Matches(row);
            if (stamps.Count == 0) continue;
            string line = DisplayText.Mask(row[(stamps[^1].Index + stamps[^1].Length)..].Trim());
            foreach (Match stamp in stamps)
            {
                long minutes = int.Parse(stamp.Groups[1].Value);
                long seconds = int.Parse(stamp.Groups[2].Value);
                int millis = int.Parse(stamp.Groups[3].Value.PadRight(3, '0'));
                lyrics.lines.Add(((minutes * 60 + seconds) * 1000 + millis - shift, line));
            }
        }
        lyrics.lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return lyrics;
    }

    public string? At(long position, int windowMs = 0)
    {
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            var line = lines[i];
            if (line.Time > position) continue;
            if (line.Text.Length == 0 || position - line.Time > 15000) return null;
            if (windowMs == 0) return line.Text;

            // Discord holds the marker for the entire update interval. Choose
            // the line nearest its midpoint, without jumping across a break.
            long midpoint = position + windowMs / 2;
            while (i + 1 < lines.Count && lines[i + 1].Time <= midpoint && lines[i + 1].Text.Length > 0)
                line = lines[++i];
            if (i + 1 < lines.Count)
            {
                var next = lines[i + 1];
                if (next.Time < position + windowMs && next.Text.Length > 0)
                    return line.Text + "\n" + next.Text;
            }
            return line.Text;
        }
        return null;
    }
}
