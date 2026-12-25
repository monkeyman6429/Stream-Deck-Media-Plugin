// Full Screen Media - plugin for StreamDock software (fifine Control Deck, Mirabox...) and Elgato Stream Deck.
// Each button previews a picture, GIF or video. Pressing it fills the whole deck; any key brings the buttons back.
//
// The deck is filled by opening a page whose keys each show one slice of the picture:
//  - StreamDock: a folder page inside the plugin, written at startup to fit the connected deck. (Its setBackground
//    command would be simpler, but the software ignores it on most models.)
//  - Elgato: a profile bundled with the plugin, one per supported deck size.
// Written for the C# 5 compiler that ships with Windows.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;
using Dict = System.Collections.Generic.Dictionary<string, object>;

static class Log
{
    static readonly object gate = new object();
    static readonly string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "plugin.log");
    public static void Write(string text)
    {
        lock (gate)
        {
            try
            {
                if (File.Exists(file) && new FileInfo(file).Length > 512 * 1024) File.Delete(file);
                File.AppendAllText(file, DateTime.Now.ToString("HH:mm:ss.fff ") + text + "\r\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

// ---------------------------------------------------------------- media

abstract class Media : IDisposable
{
    public volatile string Error;
    public volatile bool Ready;
    public virtual bool Animated { get { return false; } }
    // The frame that belongs at "seconds" after the media started.
    public abstract Bitmap Draw(double seconds, int w, int h, string fit);
    public byte[] Render(double seconds, int w, int h, string fit)
    {
        using (var bmp = Draw(seconds, w, h, fit)) return Jpeg(bmp);
    }
    public virtual void Dispose() { }

    static readonly ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
    public static byte[] Jpeg(Bitmap bmp)
    {
        using (var ms = new MemoryStream())
        using (var opts = new EncoderParameters(1))
        {
            opts.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
            bmp.Save(ms, jpeg, opts);
            return ms.ToArray();
        }
    }

    static readonly string[] VideoTypes = { ".mp4", ".m4v", ".mov", ".avi", ".wmv", ".mkv", ".webm", ".mpg", ".mpeg", ".3gp" };

    public static Media Open(string path, bool sound, int volume = 100)
    {
        if (VideoTypes.Contains(Path.GetExtension(path).ToLowerInvariant())) return new VideoMedia(path, sound, volume);
        return new ImageMedia(path);
    }

    public static RectangleF Place(double sw, double sh, int w, int h, string fit)
    {
        if (fit == "stretch" || sw <= 0 || sh <= 0) return new RectangleF(0, 0, w, h);
        double s = fit == "contain" ? Math.Min(w / sw, h / sh) : Math.Max(w / sw, h / sh);
        return new RectangleF((float)((w - sw * s) / 2), (float)((h - sh * s) / 2), (float)(sw * s), (float)(sh * s));
    }
}

class ImageMedia : Media
{
    readonly Image image;
    readonly MemoryStream data;     // GDI+ needs the stream for as long as the image lives
    readonly double[] ends;         // time at which each GIF frame finishes

    public override bool Animated { get { return ends != null; } }
    public double Length { get { return ends == null ? 0 : ends[ends.Length - 1]; } }

    public ImageMedia(string path)
    {
        data = new MemoryStream(File.ReadAllBytes(path));
        try { image = Image.FromStream(data); }
        catch (ArgumentException)
        {
            // Not a GDI+ format (webp, heic...): let the Windows codecs try.
            data.Position = 0;
            var frame = BitmapFrame.Create(data, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var png = new PngBitmapEncoder();
            png.Frames.Add(frame);
            var converted = new MemoryStream();
            png.Save(converted);
            data = converted;
            data.Position = 0;
            image = Image.FromStream(data);
        }
        if (image.PropertyIdList.Contains(0x0112))  // phone photos: EXIF rotation
        {
            switch (image.GetPropertyItem(0x0112).Value[0])
            {
                case 3: image.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                case 6: image.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                case 8: image.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
            }
        }
        if (image.RawFormat.Guid == ImageFormat.Gif.Guid)
        {
            int n = image.GetFrameCount(FrameDimension.Time);
            if (n > 1)
            {
                byte[] delays = image.PropertyIdList.Contains(0x5100) ? image.GetPropertyItem(0x5100).Value : new byte[0];
                ends = new double[n];
                double t = 0;
                for (int i = 0; i < n; i++)
                {
                    int cs = delays.Length >= i * 4 + 4 ? BitConverter.ToInt32(delays, i * 4) : 10;
                    t += (cs <= 1 ? 10 : cs) / 100.0;   // same rule browsers use
                    ends[i] = t;
                }
            }
        }
        Ready = true;
    }

    public override Bitmap Draw(double seconds, int w, int h, string fit)
    {
        if (ends != null)
        {
            double t = seconds % Length;
            int i = 0;
            while (i < ends.Length - 1 && ends[i] <= t) i++;
            image.SelectActiveFrame(FrameDimension.Time, i);
        }
        var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.InterpolationMode = ends == null ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(image, Place(image.Width, image.Height, w, h, fit));
        }
        return bmp;
    }

    public override void Dispose() { image.Dispose(); data.Dispose(); }
}

// ---------------------------------------------------------------- button

class Button
{
    public string Context, Action, Device;
    public string File = "", Fit = "cover";
    public bool Sound;
    public int Volume = 100;            // percent

    public Media Loading;               // open only while the preview is being captured
    public DateTime LoadStart;
    public List<string> Frames = new List<string>();
    public int Index;

    public void Read(object settings)
    {
        var s = settings as Dict;
        if (s == null) return;
        object v;
        if (s.TryGetValue("file", out v)) File = v as string ?? "";
        if (s.TryGetValue("fit", out v)) Fit = v as string ?? "cover";
        if (s.TryGetValue("sound", out v)) Sound = v is bool && (bool)v;
        double n;
        if (s.TryGetValue("volume", out v) && double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out n) && n >= 0 && n <= 100)
            Volume = (int)Math.Round(n);
    }
    public Dict Settings() { return new Dict { { "file", File }, { "fit", Fit }, { "sound", Sound }, { "volume", Volume } }; }

    public void DropPreview()
    {
        if (Loading != null) { Loading.Dispose(); Loading = null; }
        Frames.Clear();
        Index = 0;
    }
}

// ---------------------------------------------------------------- plugin

class Plugin
{
    // Gap is the part of the picture hidden behind the frame between two keys, so lines stay straight across keys.
    const int KeySize = 126, Gap = 24;
    const double PreviewFps = 8, PreviewSeconds = 5, ScreenFps = 10;
    static readonly string Home = AppDomain.CurrentDomain.BaseDirectory;
    static readonly bool Elgato = Directory.Exists(Path.Combine(Home, "profiles"));

    class Deck { public string Name = "D6-Pro"; public int Columns = 5, Rows = 3, Type; }
    readonly Dictionary<string, Deck> decks = new Dictionary<string, Deck>();
    string pluginUuid;

    class Tile { public string Context, Device, Sent; public int Column, Row; }

    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly Dictionary<string, Button> buttons = new Dictionary<string, Button>();
    readonly DispatcherTimer previewTimer, screenTimer;
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

    // Outgoing messages. A keyed message (a frame) replaces an unsent one with the same key, so slow links drop frames instead of lagging.
    readonly LinkedList<KeyValuePair<string, string>> outbox = new LinkedList<KeyValuePair<string, string>>();
    readonly SemaphoreSlim pending = new SemaphoreSlim(0);
    readonly ClientWebSocket ws = new ClientWebSocket();

    Media screen;                       // non-null while the deck is filled (or about to be)
    Button screenButton;
    DateTime screenStart;
    readonly Dictionary<string, Tile> tiles = new Dictionary<string, Tile>();   // keys of the temporary page, while it is open
    readonly Dictionary<string, List<string>> previews = new Dictionary<string, List<string>>();
    bool dialogOpen;

    public Plugin(string info)
    {
        try
        {
            var list = Get(json.Deserialize<Dict>(info ?? "{}"), "devices") as System.Collections.ArrayList;
            if (list != null) foreach (var d in list) AddDeck(Str(d as Dict, "id"), d as Dict);
        }
        catch (ArgumentException e) { Log.Write("unreadable -info: " + e.Message); }

        previewTimer = new DispatcherTimer(TimeSpan.FromSeconds(1 / PreviewFps), DispatcherPriority.Background, delegate { PreviewTick(); }, ui);
        screenTimer = new DispatcherTimer(DispatcherPriority.Normal, ui) { Interval = TimeSpan.FromSeconds(1 / ScreenFps) };
        screenTimer.Tick += delegate
        {
            var work = System.Diagnostics.Stopwatch.StartNew();
            ScreenTick();
            screenTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(5, 1000 / (ScreenFps * Math.Min(1, 15.0 / Math.Max(1, tiles.Count))) - work.ElapsedMilliseconds - 8));   // 8: timer slack
        };
    }

    // ---- decks

    void AddDeck(string id, Dict d)
    {
        var size = Get(d, "size") as Dict;
        if (id == null || size == null) return;
        var deck = new Deck { Name = Str(d, "name") ?? "", Columns = Convert.ToInt32(Get(size, "columns")), Rows = Convert.ToInt32(Get(size, "rows")), Type = Convert.ToInt32(Get(d, "type") ?? 0) };
        if (deck.Columns < 1 || deck.Rows < 1) return;
        decks[id] = deck;
        if (!Elgato) WritePage(deck);
    }

    Deck DeckOf(string id) { Deck d; return id != null && decks.TryGetValue(id, out d) ? d : new Deck(); }

    static string PageName(Deck deck)
    {
        if (Elgato) return deck.Type == 0 ? "profiles/Full Screen" : deck.Type == 1 ? "profiles/Full Screen Mini" : deck.Type == 2 ? "profiles/Full Screen XL" : null;
        return "fullscreen-" + new string(deck.Name.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()) + ".sdProfile";
    }

    void WritePage(Deck deck)
    {
        var keys = new Dict();
        for (int c = 0; c < deck.Columns; c++)
            for (int r = 0; r < deck.Rows; r++)
                keys[c + "," + r] = new Dict {
                    { "ActionID", string.Format("f5{0:x2}{1:x2}00-0000-4000-8000-00fullscreen", c, r) }, { "Controller", "Keypad" }, { "Name", "Full Screen Media" },
                    { "Settings", new Dict { { "tile", true } } }, { "State", 0 }, { "UUID", "com.monkeyman6429.fullscreenmedia.show" },
                    { "States", new object[] { new Dict { { "Image", "images/black.png" }, { "ShowTitle", false }, { "Title", "" } } } } };
        string dir = Path.Combine(Home, PageName(deck));
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "manifest.json"), json.Serialize(new Dict {
                { "Actions", keys }, { "DeviceModel", "20GBA9901" }, { "DeviceUUID", deck.Name }, { "Name", "Full Screen Media" }, { "Version", "1.0" } }));
        }
        catch (IOException e) { Log.Write("can't write page: " + e.Message); }
        catch (UnauthorizedAccessException e) { Log.Write("can't write page: " + e.Message); }
    }

    // ---- connection

    public async Task Run(int port, string uuid, string registerEvent)
    {
        pluginUuid = uuid;
        await ws.ConnectAsync(new Uri("ws://127.0.0.1:" + port), CancellationToken.None).ConfigureAwait(false);
        Send(null, new Dict { { "event", registerEvent }, { "uuid", uuid } });
        Log.Write("connected");
        var sender = Task.Run((Func<Task>)SendLoop);
        var buf = new byte[64 * 1024];
        var msg = new MemoryStream();
        while (ws.State == WebSocketState.Open)
        {
            var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None).ConfigureAwait(false);
            if (r.MessageType == WebSocketMessageType.Close) break;
            msg.Write(buf, 0, r.Count);
            if (!r.EndOfMessage) continue;
            string text = Encoding.UTF8.GetString(msg.ToArray());
            msg.SetLength(0);
            var ignored = ui.BeginInvoke((Action)delegate
            {
                try { Handle(json.Deserialize<Dict>(text)); }
                catch (Exception e) { Log.Write("handling failed: " + e); }
            });
        }
    }

    void Send(string key, Dict message)
    {
        string text = json.Serialize(message);
        lock (outbox)
        {
            if (key != null)
                for (var n = outbox.First; n != null; n = n.Next)
                    if (n.Value.Key == key) { n.Value = new KeyValuePair<string, string>(key, text); return; }
            outbox.AddLast(new KeyValuePair<string, string>(key, text));
        }
        pending.Release();
    }

    async Task SendLoop()
    {
        try
        {
            while (true)
            {
                await pending.WaitAsync().ConfigureAwait(false);
                string text;
                lock (outbox)
                {
                    if (outbox.Count == 0) continue;
                    text = outbox.First.Value.Value;
                    outbox.RemoveFirst();
                }
                await ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception e) { Log.Write("send stopped: " + e.Message); Environment.Exit(1); }
    }

    // ---- events

    static string Str(Dict d, string key) { object v; return d != null && d.TryGetValue(key, out v) ? v as string : null; }
    static object Get(Dict d, string key) { object v; return d != null && d.TryGetValue(key, out v) ? v : null; }

    void Handle(Dict e)
    {
        string ev = Str(e, "event"), ctx = Str(e, "context");
        var payload = Get(e, "payload") as Dict;
        Log.Write("<- " + ev + " " + ctx);
        Button b = null;
        if (ctx != null) buttons.TryGetValue(ctx, out b);

        switch (ev)
        {
            case "deviceDidConnect":
                AddDeck(Str(e, "device"), Get(e, "deviceInfo") as Dict);
                break;
            case "willAppear":
                var at = Get(payload, "coordinates") as Dict;
                if (Get(Get(payload, "settings") as Dict, "tile") is bool)
                {
                    tiles[ctx] = new Tile { Context = ctx, Device = Str(e, "device"), Column = Convert.ToInt32(Get(at, "column")), Row = Convert.ToInt32(Get(at, "row")) };
                    if (!Elgato) tiles[ctx].Row = DeckOf(tiles[ctx].Device).Rows - 1 - tiles[ctx].Row;    // StreamDock counts rows from the bottom
                    if (screen != null) screenTimer.Start();
                    break;
                }
                if (b == null) buttons[ctx] = b = new Button { Context = ctx };
                b.Action = Str(e, "action");
                b.Device = Str(e, "device");
                b.Read(Get(payload, "settings"));
                if (!Elgato && Str(Get(payload, "settings") as Dict, "ProfileUUID") != PageName(DeckOf(b.Device))) Save(b);     // StreamDock opens the page named here
                LoadPreview(b);
                break;
            case "didReceiveSettings":
                if (b == null) break;
                string before = json.Serialize(b.Settings());
                b.Read(Get(payload, "settings"));
                if (json.Serialize(b.Settings()) != before) LoadPreview(b);
                break;
            case "willDisappear":
            case "deleteAction":
                if (tiles.Remove(ctx) && tiles.Count == 0) Stop();
                if (b == null) break;
                b.DropPreview();
                buttons.Remove(ctx);
                break;

            // Both ways act on release, so letting go of the key never lands on the page that just appeared.
            case "keyUp":
                if (tiles.ContainsKey(ctx)) Back(tiles[ctx]);
                else if (b != null && screen == null) Show(b);
                break;

            case "sendToPlugin":
                if (b == null)
                {
                    string own = Str(payload, "context");
                    if (own != null) buttons.TryGetValue(own, out b);
                }
                if (b != null) FromInspector(b, payload);
                break;
        }
    }

    void FromInspector(Button b, Dict p)
    {
        switch (Str(p, "cmd"))
        {
            case "browse":
                if (dialogOpen) return;
                dialogOpen = true;
                try
                {
                    using (var owner = new WF.Form { TopMost = true, ShowInTaskbar = false, Opacity = 0, StartPosition = WF.FormStartPosition.CenterScreen, Size = new Size(1, 1), FormBorderStyle = WF.FormBorderStyle.None })
                    using (var dlg = new WF.OpenFileDialog())
                    {
                        dlg.Title = "Choose a picture, GIF or video";
                        dlg.Filter = "Pictures, GIFs and videos|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.mp4;*.m4v;*.mov;*.avi;*.wmv;*.mkv;*.webm;*.mpg;*.mpeg;*.3gp|All files|*.*";
                        if (b.File != "" && Directory.Exists(Path.GetDirectoryName(b.File))) dlg.InitialDirectory = Path.GetDirectoryName(b.File);
                        owner.Show();
                        owner.Activate();
                        if (dlg.ShowDialog(owner) != WF.DialogResult.OK) return;
                        b.File = dlg.FileName;
                    }
                }
                finally { dialogOpen = false; }
                break;
            case "clear": b.File = ""; break;
            case "set": b.Read(p); break;
            case "hello": Tell(b, null); return;
            default: return;
        }
        Save(b);
        Tell(b, null);
        LoadPreview(b);
    }

    void Save(Button b)
    {
        var s = b.Settings();
        if (!Elgato) s["ProfileUUID"] = PageName(DeckOf(b.Device));
        Send(null, new Dict { { "event", "setSettings" }, { "context", b.Context }, { "payload", s } });
    }

    void Tell(Button b, string error)
    {
        var p = b.Settings();
        p["error"] = error ?? (b.File != "" && !System.IO.File.Exists(b.File) ? "This file was moved or deleted. Choose it again." : "");
        Send(null, new Dict { { "event", "sendToPropertyInspector" }, { "action", b.Action }, { "context", b.Context }, { "payload", p } });
    }

    static string CantPlay(string why)
    {
        if (why.Contains("DRM")) return "This video is copy-protected, so it can't be shown.";
        return "Windows can't play this video (" + why.Split('\r', '\n')[0].TrimEnd('.') + "). Try an MP4 (H.264).";
    }

    void Alert(Button b, string error)
    {
        Log.Write("error: " + error);
        Send(null, new Dict { { "event", "showAlert" }, { "context", b.Context } });
        Tell(b, error);
    }

    // ---- button previews

    void SetKey(Button b, string image) { SetKey(b.Context, image); }

    void SetKey(string context, string image)
    {
        Send("key:" + context, new Dict { { "event", "setImage" }, { "context", context },
            { "payload", new Dict { { "image", image }, { "target", 0 } } } });
    }

    static string DataUrl(byte[] jpeg) { return "data:image/jpeg;base64," + Convert.ToBase64String(jpeg); }

    static string PreviewKey(Button b) { return b.File + "|" + File.GetLastWriteTimeUtc(b.File).Ticks + "|" + b.Fit; }

    void LoadPreview(Button b)
    {
        b.DropPreview();
        if (b.File == "")
        {
            string icon = Path.Combine(Home, "images", "key.png");
            if (File.Exists(icon)) SetKey(b, "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(icon)));
            return;
        }
        if (!File.Exists(b.File)) { Alert(b, "This file was moved or deleted. Choose it again."); return; }
        List<string> known;
        if (previews.TryGetValue(PreviewKey(b), out known)) { b.Frames.AddRange(known); SetKey(b, b.Frames[0]); return; }
        try
        {
            var m = Media.Open(b.File, false);
            var img = m as ImageMedia;
            if (img == null) { b.Loading = m; b.LoadStart = DateTime.UtcNow; return; }     // video: captured in PreviewTick
            using (img)
            {
                double length = Math.Min(img.Length, 2 * PreviewSeconds);
                int n = Math.Max(1, (int)Math.Round(length * PreviewFps));
                for (int i = 0; i < n; i++) b.Frames.Add(DataUrl(img.Render(i / PreviewFps, KeySize, KeySize, b.Fit)));
            }
            previews[PreviewKey(b)] = b.Frames.ToList();
            SetKey(b, b.Frames[0]);
        }
        catch (Exception e) { b.DropPreview(); Alert(b, "Can't open this file: " + e.Message); }
    }

    void PreviewTick()
    {
        foreach (var b in buttons.Values.ToList())
        {
            if (b.Loading != null)
            {
                double waited = (DateTime.UtcNow - b.LoadStart).TotalSeconds;
                if (b.Loading.Error != null || (!b.Loading.Ready && waited > 15))
                {
                    string why = b.Loading.Error ?? "timed out";
                    b.DropPreview();
                    Alert(b, CantPlay(why));
                    continue;
                }
                if (!b.Loading.Ready) continue;
                b.Frames.Add(DataUrl(b.Loading.Render(0, KeySize, KeySize, b.Fit)));
                SetKey(b, b.Frames[b.Frames.Count - 1]);
                if (b.Frames.Count >= PreviewFps * PreviewSeconds) { previews[PreviewKey(b)] = b.Frames.ToList(); b.Loading.Dispose(); b.Loading = null; b.Index = 0; }
            }
            else if (b.Frames.Count > 1)
            {
                b.Index = (b.Index + 1) % b.Frames.Count;
                SetKey(b, b.Frames[b.Index]);
            }
        }
    }

    // ---- whole deck

    void Show(Button b)
    {
        if (b.File == "") { Alert(b, "Choose a file for this button first."); return; }
        if (!File.Exists(b.File)) { Alert(b, "This file was moved or deleted. Choose it again."); return; }
        if (PageName(DeckOf(b.Device)) == null) { Alert(b, "Full screen isn't available for this Stream Deck model yet."); return; }
        try { screen = Media.Open(b.File, b.Sound, b.Volume); }
        catch (Exception e) { Alert(b, "Can't open this file: " + e.Message); return; }
        screenButton = b;
        screenStart = DateTime.UtcNow;
        if (Elgato) SwitchProfile(b.Device, PageName(DeckOf(b.Device)));
        else Send(null, new Dict { { "event", "onSwitchToFolderProfile" }, { "action", b.Action }, { "context", b.Context }, { "device", b.Device },
            { "payload", new Dict { { "settings", new Dict { { "tile", true } } } } } });
        screenTimer.Start();
        Log.Write("show " + Path.GetExtension(b.File));
    }

    void ScreenTick()
    {
        if (screen == null) return;
        var b = screenButton;
        double t = (DateTime.UtcNow - screenStart).TotalSeconds;
        string problem = screen.Error != null ? CantPlay(screen.Error)
            : !screen.Ready && t > 15 ? CantPlay("timed out")
            : tiles.Count == 0 && t > (Elgato ? 60 : 4) ? "The software didn't open the full screen page." : null;
        if (problem != null)
        {
            if (tiles.Count > 0) Back(tiles.Values.First());
            Stop();
            Alert(b, problem);
            return;
        }
        if (!screen.Ready || tiles.Count == 0) return;

        var deck = DeckOf(b.Device);
        using (var all = screen.Draw(t, deck.Columns * (KeySize + Gap) - Gap, deck.Rows * (KeySize + Gap) - Gap, b.Fit))
            foreach (var tile in tiles.Values)
            {
                if (tile.Device != b.Device || tile.Column >= deck.Columns || tile.Row < 0 || tile.Row >= deck.Rows) continue;
                string url;
                using (var key = all.Clone(new Rectangle(tile.Column * (KeySize + Gap), tile.Row * (KeySize + Gap), KeySize, KeySize), all.PixelFormat))
                    url = DataUrl(Media.Jpeg(key));
                if (url == tile.Sent) continue;     // nothing moved on this key
                tile.Sent = url;
                SetKey(tile.Context, url);
            }
        if (!screen.Animated && tiles.Count == deck.Columns * deck.Rows) screenTimer.Stop();
    }

    void SwitchProfile(string device, string profile)
    {
        var p = new Dict();
        if (profile != null) p["profile"] = profile;    // without one, Elgato returns to where the user was
        Send(null, new Dict { { "event", "switchToProfile" }, { "context", pluginUuid }, { "device", device }, { "payload", p } });
    }

    void Back(Tile tile)
    {
        if (Elgato) SwitchProfile(tile.Device, null);
        else Send(null, new Dict { { "event", "onSwitchFromFolderProfile" }, { "action", "com.monkeyman6429.fullscreenmedia.show" },
            { "context", tile.Context }, { "device", tile.Device }, { "payload", new Dict() } });
        Log.Write("back");
    }

    void Stop()
    {
        screenTimer.Stop();
        if (screen != null) screen.Dispose();
        screen = null;
        screenButton = null;
    }
}

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Log.Write("crash: " + e.ExceptionObject); };
        var a = new Dictionary<string, string>();
        for (int i = 0; i + 1 < args.Length; i += 2) a[args[i].TrimStart('-')] = args[i + 1];

        // FullScreenMedia.exe -dump <media> -out <prefix>: renders a few frames to disk, for testing without a deck.
        if (a.ContainsKey("dump")) return Dump(a["dump"], a["out"]);

        int port;
        if (!a.ContainsKey("port") || !int.TryParse(a["port"], out port) || !a.ContainsKey("pluginUUID") || !a.ContainsKey("registerEvent"))
        {
            WF.MessageBox.Show("This is a plugin. It is started by your deck software (see the README for how to install it).", "Full Screen Media");
            return 1;
        }
        WF.Application.EnableVisualStyles();
        var plugin = new Plugin(a.ContainsKey("info") ? a["info"] : null);
        // When the software closes, the connection ends and so does this process.
        Task.Run(() => plugin.Run(port, a["pluginUUID"], a["registerEvent"])).ContinueWith(t =>
        {
            Log.Write(t.IsFaulted ? "connection lost: " + t.Exception.GetBaseException().Message : "connection closed");
            Environment.Exit(0);
        });
        Dispatcher.Run();
        return 0;
    }

    static int Dump(string file, string prefix)
    {
        var m = Media.Open(file, false);
        var start = DateTime.UtcNow;
        int n = 0, result = 1;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += delegate
        {
            if (m.Error != null || (DateTime.UtcNow - start).TotalSeconds > 15)
            {
                File.WriteAllText(prefix + "error.txt", m.Error ?? "timed out");
                Dispatcher.ExitAllFrames();
            }
            if (!m.Ready) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var bytes = m.Render(n * 0.5, 800, 480, "cover");
            File.WriteAllBytes(prefix + n + ".jpg", bytes);
            File.AppendAllText(prefix + "times.txt", sw.ElapsedMilliseconds + "ms " + bytes.Length + "\r\n");
            if (++n == 4) { result = 0; Dispatcher.ExitAllFrames(); }
        };
        timer.Start();
        Dispatcher.Run();
        return result;
    }
}
