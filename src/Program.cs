global using System.IO;
using System.Text.Json;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "Local\\Nightwave-1587525151602376898", out bool first);
        if (!first)
        {
            if (!args.Contains("--background"))
                MessageBox.Show("Nightwave is running. Open it from the system tray while Spotify is open.", "Nightwave");
            return;
        }
        ApplicationConfiguration.Initialize();
        using var player = new Player();
        using var context = new ApplicationContext(player);
        player.Start(args.Contains("--background"));
        Application.Run(context);
    }
}

sealed class Player : Form
{
    static readonly Color Mint = Color.FromArgb(116, 240, 211);
    static readonly Color Muted = Color.FromArgb(173, 181, 205);
    readonly Presence presence = new();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    readonly System.Windows.Forms.Timer lyricTimer = new() { Interval = 125 };
    readonly Label lyricPreview = LabelAt(24, 202, 416, 50, 11, Color.White);
    readonly PictureBox cover = new() { SizeMode = PictureBoxSizeMode.Zoom, Bounds = new(24, 76, 112, 112) };
    readonly Label title = LabelAt(154, 86, 286, 38, 15, Color.White, true);
    readonly Label artist = LabelAt(155, 128, 284, 28, 11, Muted);
    readonly Label playback = LabelAt(155, 157, 284, 25, 9, Mint);
    readonly Label status = LabelAt(24, 268, 265, 35, 10, Muted);
    readonly Button toggle = new() { Bounds = new(295, 265, 145, 40), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    readonly NotifyIcon tray;
    readonly ToolStripMenuItem share = new();
    readonly CheckBox startup = new()
    {
        Bounds = new(24, 321, 250, 36), Text = "Start with Windows",
        ForeColor = Muted, Font = new Font("Segoe UI", 10), Cursor = Cursors.Hand
    };
    readonly ToolStripMenuItem startupMenu = new("Start with Windows");
    readonly ToolStripMenuItem lyricsMenu = new("Show lyrics on Discord");
    readonly string lyricsDisabled = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nightwave", "lyrics-off");
    CancellationTokenSource? lyricRequest;
    Task<Lyrics?>? lyrics;
    string? lyric;
    string? cardLyrics;
    long position;
    int duration;
    readonly string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nightwave", "last.json");
    GlobalSystemMediaTransportControlsSessionManager? manager;
    Track? current;
    DateTime retryArtwork;
    readonly Dictionary<string, string> albumCovers = new();
    string? thumbnailKey;
    bool hasThumbnail;
    int artworkAttempts;
    bool enabled = true;
    bool busy;
    bool spotifyOpen;
    string windowTitle = "";
    string? pendingTitle;
    long titleChangedAt;
    bool usingWindow;
    DateTime nextSessionRefresh;
    DateTime nextWindowLookup;
    bool quitting;

    static Label LabelAt(int x, int y, int width, int height, float size, Color color, bool bold = false) =>
        new() { Bounds = new(x, y, width, height), ForeColor = color, AutoEllipsis = true,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleLeft };

    public Player()
    {
        Text = "Nightwave";
        Icon = SystemIcons.Application;
        ClientSize = new(464, 380);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Color.FromArgb(19, 22, 36);
        var brand = LabelAt(24, 16, 210, 38, 16, Color.White, true);
        brand.Text = "Nightwave";
        var source = LabelAt(245, 20, 195, 30, 10, Muted);
        source.Text = "Spotify   →   Discord";
        source.TextAlign = ContentAlignment.MiddleRight;
        toggle.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        toggle.FlatAppearance.BorderSize = 0;
        toggle.Click += (_, _) => Toggle();
        var hide = new Button
        {
            Bounds = new(295, 321, 145, 36), Text = "Hide to tray",
            FlatStyle = FlatStyle.Flat, ForeColor = Muted, Cursor = Cursors.Hand
        };
        hide.Click += (_, _) => Hide();
        Controls.AddRange([brand, source, cover, title, artist, playback, lyricPreview, status, toggle, hide, startup]);
        startup.Checked = startupMenu.Checked = Startup.Enabled;
        startup.Click += (_, _) => SetStartup(startup.Checked);
        startupMenu.Click += (_, _) => SetStartup(!startupMenu.Checked);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Nightwave", null, (_, _) => Restore());
        share.Click += (_, _) => Toggle();
        menu.Items.Add(share);
        lyricsMenu.Checked = !File.Exists(lyricsDisabled);
        lyricsMenu.Click += (_, _) => ToggleLyrics();
        menu.Items.Add(lyricsMenu);
        menu.Items.Add(startupMenu);
        menu.Items.Add("Hide to tray", null, (_, _) => Hide());
        menu.Items.Add("Quit", null, (_, _) => { quitting = true; Close(); });
        tray = new NotifyIcon { Icon = Icon, Text = Text, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => Restore();
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) Hide(); };
        try { current = JsonSerializer.Deserialize<Track>(File.ReadAllText(cache)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        RefreshDisplay();
        timer.Tick += async (_, _) => await Poll();
        lyricTimer.Tick += async (_, _) => await UpdateLine();
    }

    public void Start(bool background)
    {
        // Create the handle for the tray and message loop without showing the window.
        _ = Handle;
        CheckSpotify();
        if (!background && spotifyOpen) Restore();
        timer.Start();
        _ = Poll();
    }

    void CheckSpotify()
    {
        bool open = Artwork.SpotifyWindow(out var caption) != IntPtr.Zero;
        if (caption != windowTitle)
        {
            titleChangedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            windowTitle = caption;
            pendingTitle = null;
            nextWindowLookup = DateTime.MinValue;
        }
        if (open == spotifyOpen) return;
        spotifyOpen = open;
        tray.Visible = open;
        if (open) return;
        Hide();
        usingWindow = false;
        manager = null;
        ResetLyrics();
        current = Idle();
        RefreshDisplay();
    }

    void Restore()
    {
        startup.Checked = startupMenu.Checked = Startup.Enabled;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    void SetStartup(bool enable)
    {
        try { Startup.SetEnabled(enable); }
        catch (Exception error)
        {
            MessageBox.Show("Could not change Windows startup. " + error.Message, "Nightwave");
        }
        startup.Checked = startupMenu.Checked = Startup.Enabled;
    }

    void Toggle()
    {
        enabled = !enabled;
        presence.Dispose();
        if (!enabled) lyricTimer.Stop();
        RefreshDisplay();
        if (enabled) _ = Poll();
    }

    void ToggleLyrics()
    {
        try
        {
            if (lyricsMenu.Checked)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(lyricsDisabled)!);
                File.WriteAllText(lyricsDisabled, "");
                ResetLyrics();
            }
            else File.Delete(lyricsDisabled);
            lyricsMenu.Checked = !File.Exists(lyricsDisabled);
            _ = Poll();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(e.Message, "Nightwave");
        }
    }

    void ResetLyrics()
    {
        lyricTimer.Stop();
        lyricPreview.Text = "";
        lyricRequest?.Cancel();
        lyricRequest?.Dispose();
        lyricRequest = null;
        lyrics = null;
        lyric = null;
        cardLyrics = null;
        duration = 0;
    }

    void SampleLine()
    {
        if (lyrics is not { IsCompletedSuccessfully: true } || lyrics.Result is null || current is null) return;
        if (!current.Playing && lyric != null)
        {
            cardLyrics = lyric;
            return;
        }
        long elapsed = current.Playing && current.Start > 0
            ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - current.Start : position;
        lyric = lyrics.Result.At(elapsed);
        cardLyrics = current.Playing ? lyrics.Result.At(elapsed, Presence.LyricWindowMs) : lyric;
        lyricPreview.Text = lyric is null ? "" : "> " + lyric;
    }

    async Task UpdateLine()
    {
        if (busy || !enabled || !spotifyOpen || current is not { Playing: true }) return;
        busy = true;
        try
        {
            SampleLine();
            await Publish();
        }
        finally { busy = false; }
    }

    async Task Publish()
    {
        try
        {
            using var timeout = new CancellationTokenSource(4000);
            await presence.Update(current, timeout.Token, cardLyrics);
            if (enabled) status.Text = string.IsNullOrWhiteSpace(current?.Cover)
                ? "Waiting for cover art" : "●   Shared with Discord";
        }
        catch (Exception e)
        {
            lyricTimer.Stop();
            presence.Dispose();
            if (enabled) status.Text = e is IOException ? e.Message : "Reconnecting to Discord…";
        }
    }

    void RefreshDisplay()
    {
        title.Text = DisplayText.Mask(current?.Title ?? "Waiting for Spotify");
        artist.Text = DisplayText.Mask(current?.Artist ?? "Play a track to get started");
        playback.Text = current is null ? "" : current.Playing ? "NOW PLAYING" : "LAST PLAYED";
        toggle.Text = share.Text = enabled ? "Pause sharing" : "Resume sharing";
        toggle.BackColor = enabled ? Color.FromArgb(48, 54, 78) : Mint;
        toggle.ForeColor = enabled ? Color.White : BackColor;
        status.Text = enabled ? "Connecting to Discord…" : "Sharing paused";
    }

    void RefreshSession()
    {
        if (DateTime.UtcNow < nextSessionRefresh) return;
        manager = null;
        nextSessionRefresh = DateTime.UtcNow.AddSeconds(10);
    }

    async Task<Track?> ReadWindow(string? mediaTitle, string? mediaArtist, bool stale)
    {
        int split = windowTitle.IndexOf(" - ", StringComparison.Ordinal);
        if (split <= 0 || split + 3 >= windowTitle.Length) return null;
        string artistName = windowTitle[..split].Trim();
        string trackName = windowTitle[(split + 3)..].Trim();
        if (trackName.Equals(mediaTitle, StringComparison.OrdinalIgnoreCase) &&
            artistName.Equals(mediaArtist, StringComparison.OrdinalIgnoreCase))
        {
            pendingTitle = null;
            return null;
        }
        bool matchesLast = current?.Title == trackName && current.Artist == artistName;
        if (usingWindow && matchesLast)
        {
            if (current!.End > 0 && current.End < DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) return Idle();
            return current;
        }
        // A short disagreement during a track change is normal. Re-read the
        // media session before trusting a newer window caption.
        if (pendingTitle != windowTitle)
        {
            pendingTitle = windowTitle;
            RefreshSession();
            return null;
        }
        if (!stale && (current?.Title != mediaTitle || current?.Artist != mediaArtist || matchesLast)) return null;
        if (!stale && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - titleChangedAt > 10000) return null;
        if (DateTime.UtcNow < nextWindowLookup) return null;
        nextWindowLookup = DateTime.UtcNow.AddSeconds(30);
        (string? Cover, string Album, int Seconds) match;
        try { match = await CoverLookup.FindTrack(trackName, artistName); }
        catch (Exception) { return null; }
        if (match.Cover is null) return null;
        if (windowTitle != pendingTitle) return null;
        ResetLyrics();
        usingWindow = true;
        duration = match.Seconds;
        // Only estimate a start time for a change observed during playback.
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long start = current is { Playing: true } && !matchesLast && now - titleChangedAt <= 10000 ? titleChangedAt : 0;
        if (start > 0 && lyricsMenu.Checked)
        {
            lyricRequest = new CancellationTokenSource();
            lyrics = Lyrics.Fetch(trackName, artistName, match.Album, duration, lyricRequest.Token);
        }
        cover.Image?.Dispose();
        cover.Image = null;
        hasThumbnail = false;
        return new Track(trackName, artistName, true, start, start == 0 ? 0 : start + duration * 1000L, match.Cover);
    }

    async Task<Track?> ReadSpotify()
    {
        manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        var session = manager.GetSessions()
            .Where(s => s.SourceAppUserModelId.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase)
                || s.SourceAppUserModelId.StartsWith("SpotifyAB.SpotifyMusic_", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            .FirstOrDefault();
        if (session is null)
        {
            RefreshSession();
            return await ReadWindow(null, null, true) ?? Idle();
        }
        var media = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        if (string.IsNullOrWhiteSpace(media?.Title) || string.IsNullOrWhiteSpace(media.Artist))
            return await ReadWindow(null, null, true) ?? Idle();
        var playing = session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        long start = 0, end = 0;
        var t = session.GetTimelineProperties();
        var now = DateTimeOffset.UtcNow;
        bool expired = playing && t.EndTime > TimeSpan.Zero && t.LastUpdatedTime + (t.EndTime - t.Position) < now;
        bool stale = playing && (expired || now - t.LastUpdatedTime > TimeSpan.FromSeconds(10));
        if (stale) RefreshSession();
        if (playing)
        {
            var fallback = await ReadWindow(media.Title, media.Artist, stale);
            if (fallback != null) return fallback;
            if (expired) return Idle();
        }
        usingWindow = false;
        if (playing)
        {
            if (t.EndTime > t.Position && t.Position >= TimeSpan.Zero)
            {
                start = (t.LastUpdatedTime - t.Position).ToUnixTimeMilliseconds();
                end = start + (long)t.EndTime.TotalMilliseconds;
                if (end < DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) start = end = 0;
                if (current is { Playing: true } && Math.Abs(current.Start - start) < 1500 && current.End - current.Start == end - start)
                    (start, end) = (current.Start, current.End);
            }
        }
        bool changed = media.Title != current?.Title || media.Artist != current.Artist;
        int seconds = (int)Math.Round(t.EndTime.TotalSeconds);
        if (changed || (seconds > 0 && duration > 0 && Math.Abs(duration - seconds) > 2)) ResetLyrics();
        if (seconds > 0) duration = seconds;
        position = (long)t.Position.TotalMilliseconds;
        if (playing && lyricsMenu.Checked && lyrics is null && duration > 0)
        {
            lyricRequest = new CancellationTokenSource();
            lyrics = Lyrics.Fetch(media.Title, media.Artist, media.AlbumTitle, duration, lyricRequest.Token);
        }
        var next = changed ? new Track(media.Title, media.Artist, playing, start, end, null)
            : current! with { Playing = playing, Start = start, End = end };
        if (changed || !hasThumbnail)
        {
            await SetCover(media.Thumbnail);
            if (changed) artworkAttempts = 0;
        }
        if (next.Cover is null && thumbnailKey != null && albumCovers.TryGetValue(thumbnailKey, out var cached))
            next = next with { Cover = cached };
        if ((next.Cover is null || next.TrackUrl is null || next.ArtistUrl is null) && (changed || DateTime.UtcNow >= retryArtwork))
        {
            try { next = await Artwork.Resolve(next); }
            catch (Exception) { }
            if (next.Cover is null && hasThumbnail && (artworkAttempts == 0 || artworkAttempts == 3))
            {
                try
                {
                    using var local = new Bitmap(cover.Image!);
                    next = next with { Cover = await CoverLookup.Find(media.AlbumTitle, media.Artist, local) };
                }
                catch (Exception) { }
            }
            artworkAttempts++;
            retryArtwork = DateTime.UtcNow.AddSeconds(next.Cover is null && artworkAttempts <= 3 ? 2 : 30);
        }
        if (thumbnailKey != null && next.Cover != null)
            albumCovers[thumbnailKey] = next.Cover;
        return next;
    }

    void SaveTrack(Track track)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            File.WriteAllText(cache, JsonSerializer.Serialize(track with { Playing = false, Start = 0, End = 0 }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    Track? Idle() => current is null ? null : current with { Playing = false, Start = 0, End = 0 };

    async Task SetCover(IRandomAccessStreamReference? thumbnail)
    {
        thumbnailKey = null;
        hasThumbnail = false;
        Image? picture = null;
        try
        {
            if (thumbnail != null)
            {
                using var stream = await thumbnail.OpenReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
                using var bytes = new MemoryStream();
                await stream.AsStreamForRead().CopyToAsync(bytes).WaitAsync(TimeSpan.FromSeconds(2));
                bytes.Position = 0;
                using var image = Image.FromStream(bytes);
                picture = new Bitmap(image);
                thumbnailKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes.ToArray()));
                hasThumbnail = true;
            }
        }
        catch (Exception) { }
        cover.Image?.Dispose();
        cover.Image = picture;
    }

    async Task Poll()
    {
        CheckSpotify();
        if (busy || !enabled) return;
        busy = true;
        try
        {
            if (!spotifyOpen)
            {
                using var clearTimeout = new CancellationTokenSource(2000);
                await presence.Update(null, clearTimeout.Token);
                presence.Dispose();
                return;
            }
            Track? next;
            try { next = await ReadSpotify(); }
            catch (Exception)
            {
                manager = null;
                next = await ReadWindow(null, null, true) ?? Idle();
            }
            if (IsDisposed || !enabled || !spotifyOpen) return;
            if (current != next)
            {
                if (next != null && (next.Title != current?.Title || next.Artist != current.Artist ||
                    next.Cover != current.Cover || next.TrackUrl != current.TrackUrl || next.ArtistUrl != current.ArtistUrl))
                    SaveTrack(next);
                current = next;
                RefreshDisplay();
            }
            if (current is null) { status.Text = "Waiting for a track"; return; }
            SampleLine();
            lyricTimer.Enabled = current.Playing && current.Start > 0 && lyrics is { IsCompletedSuccessfully: true, Result: not null };
            if (lyrics is { IsFaulted: true }) _ = lyrics.Exception;
            await Publish();
        }
        catch (Exception e)
        {
            presence.Dispose();
            if (enabled) status.Text = e is IOException ? e.Message : "Reconnecting to Discord…";
        }
        finally { busy = false; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!quitting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Dispose();
        ResetLyrics();
        lyricTimer.Dispose();
        presence.Dispose();
        tray.Dispose();
        cover.Image?.Dispose();
        base.OnFormClosed(e);
    }
}
