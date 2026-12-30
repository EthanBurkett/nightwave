using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Automation;

static class Artwork
{
    static readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(5) };

    internal static IntPtr SpotifyWindow() => SpotifyWindow(out _);

    internal static IntPtr SpotifyWindow(out string title)
    {
        title = "";
        var processes = Process.GetProcessesByName("Spotify");
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    var handle = process.MainWindowHandle;
                    if (handle == IntPtr.Zero) continue;
                    title = process.MainWindowTitle;
                    return handle;
                }
                catch (InvalidOperationException) { }
            }
            return IntPtr.Zero;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    // Only read the current track and album hyperlinks from Spotify's playback controls.
    static (string? Track, string? Artist, string? Album) GetLinks(string title, string artist)
    {
        var handle = SpotifyWindow();
        if (handle == IntPtr.Zero) return default;
        var window = AutomationElement.FromHandle(handle);
        var panel = window.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "Desktop_PanelContainer_Id"));
        var bar = window.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.NameProperty, "Now playing bar"));
        var track = panel == null ? null : FindLink(panel, title, "track");
        if (bar == null) return (track, null, null);
        var album = FindLink(bar, title, "album");
        var artistLink = FindLink(bar, artist, "artist");
        return (track, artistLink, album);
    }

    static string? FindLink(AutomationElement section, string title, string kind)
    {
        var links = section.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink));
        foreach (AutomationElement link in links)
        {
            if (link.Current.Name != title || !link.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern)) continue;
            var value = ((ValuePattern)pattern).Current.Value;
            var match = Regex.Match(value, @"^https://xpui\.app\.spotify\.com/" + kind + @"/([a-zA-Z0-9]{22})(?:[?#]|$)");
            if (match.Success) return "https://open.spotify.com/" + kind + "/" + match.Groups[1].Value;
        }
        return null;
    }

    public static async Task<Track> Resolve(Track track)
    {
        var links = await Task.Run(() => GetLinks(track.Title, track.Artist)).WaitAsync(TimeSpan.FromSeconds(4));
        track = track with { TrackUrl = links.Track ?? track.TrackUrl, ArtistUrl = links.Artist ?? track.ArtistUrl };
        var link = links.Track ?? links.Album;
        if (link is null || track.Cover != null) return track;
        try
        {
            using var result = JsonDocument.Parse(await client.GetStringAsync("https://open.spotify.com/oembed?url=" + Uri.EscapeDataString(link)));
            var thumbnail = result.RootElement.GetProperty("thumbnail_url").GetString();
            if (Uri.TryCreate(thumbnail, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
                (uri.Host == "i.scdn.co" || uri.Host.EndsWith(".spotifycdn.com", StringComparison.Ordinal)))
                return track with { Cover = thumbnail };
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException) { }
        return track;
    }
}
