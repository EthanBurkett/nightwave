using System.Net.Http;
using System.Text.Json;

static class CoverLookup
{
    static readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(4) };

    public static async Task<(string? Cover, string Album, int Seconds)> FindTrack(string title, string artist)
    {
        string query = Uri.EscapeDataString(title + " " + artist);
        using var result = JsonDocument.Parse(await client.GetStringAsync("https://api.deezer.com/search?q=" + query + "&limit=10"));
        if (!result.RootElement.TryGetProperty("data", out var tracks)) return default;
        foreach (var item in tracks.EnumerateArray())
        {
            if (!string.Equals(item.GetProperty("title").GetString(), title, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(item.GetProperty("artist").GetProperty("name").GetString(), artist, StringComparison.OrdinalIgnoreCase))
                continue;
            var album = item.GetProperty("album");
            var url = album.GetProperty("cover_medium").GetString();
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == "cdn-images.dzcdn.net")
                return (url, album.GetProperty("title").GetString() ?? "", item.GetProperty("duration").GetInt32());
        }
        return default;
    }

    public static async Task<string?> Find(string album, string artist, Image localCover)
    {
        if (string.IsNullOrWhiteSpace(album)) return null;
        var query = $"artist:\"{artist.Replace("\"", "")}\" album:\"{album.Replace("\"", "")}\"";
        var endpoint = "https://api.deezer.com/search/album?q=" + Uri.EscapeDataString(query);
        using var result = JsonDocument.Parse(await client.GetStringAsync(endpoint));
        if (!result.RootElement.TryGetProperty("data", out var albums)) return null;
        foreach (var item in albums.EnumerateArray())
        {
            if (!string.Equals(item.GetProperty("title").GetString(), album, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(item.GetProperty("artist").GetProperty("name").GetString(), artist, StringComparison.OrdinalIgnoreCase))
                continue;
            var url = item.GetProperty("cover_medium").GetString();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                uri.Host != "cdn-images.dzcdn.net") continue;
            using var stream = await client.GetStreamAsync(uri);
            using var image = Image.FromStream(stream);
            if (Matches(localCover, image)) return url;
        }
        return null;
    }

    // Compare the cover at low resolution so JPEG compression and resizing don't affect the match.
    static bool Matches(Image original, Image candidate)
    {
        const int size = 16;
        using var a = new Bitmap(original, size, size);
        using var b = new Bitmap(candidate, size, size);
        int difference = 0;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var left = a.GetPixel(x, y);
            var right = b.GetPixel(x, y);
            difference += Math.Abs(left.R - right.R) + Math.Abs(left.G - right.G) + Math.Abs(left.B - right.B);
        }
        return difference < 18 * 3 * size * size;
    }
}
