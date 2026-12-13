using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using NAudio.Wave;
using StreamAssist.Components.Audio.Background;
using StreamAssist.Components.Input.Background;
using StreamAssist.Components.OBS.Background;
using StreamAssist.Components.Theme.Model;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Connections;
using StreamAssist.Core.Persistence;
using StreamAssist.Shell;

namespace StreamAssist.Components.Widgets.Background;



// runs the widgets: the server their pages come from (started once at startup, or on Start / Retry on the Connections
// tab, a failure logged once): each canvas's page (OBS's browser source) holds a frame per widget, laid out as its
// boxes say, each frame showing its widget's own page. What each page is told to draw (everything when it connects,
// then each change; a canvas's page its layout), and the
// run each queue widget has going: a spin's timing (the ticks as slices pass the pointer, the win sound when it stops,
// Land, then Finish once its winner has shown), a plinko drop's physics (stepped 50 times a second, sent to its pages
// each time) and its pin and win sounds, a clip's length (it's finished then, the next queued one plays; its sound is
// the page's, so OBS's), an alert's length (its video's when it stretches to it) and its sound, started with the
// picture and faded with it. Each Mic Bounce's level from its microphone box (50 times a second); each image party's
// items (moved 50 times a second, sent to its pages each time) and their shapes (read from their files). Each full
// meter's alarms (each on meter alarm going off for it), its sound looped until it isn't full (its page flashes in
// step from when it started). Sounds play
// through the app (the widget's output device), not OBS. Only the config in use's widgets run: a widget that stops
// being in use (removed, another config picked) ends what it had queued. Each time OBS connects (at startup, Connect,
// Retry), its browser sources showing a canvas are reloaded: one OBS loaded before the app served it stays empty
public sealed class WidgetManager : IDisposable
{
    // constants



    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan MinTickGap = TimeSpan.FromMilliseconds(45); // faster than this, ticks are skipped
    private static readonly TimeSpan PausedPoll = TimeSpan.FromMilliseconds(50); // a paused run's timing looks again this often



    // private



    private readonly WidgetsComponentModel _model;
    private readonly ThemeComponentModel? _theme; // its WheelMinTextSize goes to the wheels' pages
    private readonly MicrophoneManager? _microphones; // listens to the inputs (none in the tests)
    private readonly ObsManager? _obs; // reloads the widgets' browser sources when it connects (none in the tests)
    private bool _wasObsConnected;
    private readonly WidgetServer _server;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock;
    private readonly Dictionary<WidgetRun, CancellationTokenSource> _timings; // spins, clips and alerts running, timed
    private readonly Dictionary<PlinkoWidget, PlinkoSounds> _plinkos; // the boards with a drop running, and their sounds
    private readonly Dictionary<AlertRun, SoundPlayback> _alertSounds; // the alerts' sounds playing
    private readonly Dictionary<MeterWidget, MeterAlarm> _alarms; // the meters whose alarms are going (they're full)
    private WidgetsConfigModel? _config; // the one listened to
    private readonly List<WidgetModel> _widgets; // its widgets, listened to
    private TimeSpan _lastTick;



    // public



    public ConnectionStatus Status { get; private set; }
    public string StatusMessage { get; private set; }



    // events



    public event Action? StatusChanged;



    // constructor



    public WidgetManager(WidgetsComponentModel model, MicrophoneManager? microphones, ThemeComponentModel? theme = null, ObsManager? obs = null)
    {
        _model = model;
        _theme = theme;
        _microphones = microphones;
        _obs = obs;
        _wasObsConnected = obs?.IsConnected ?? false;
        _server = new(PageFor, ReadAsset);
        _clock = Stopwatch.StartNew();
        _timings = [];
        _plinkos = [];
        _alertSounds = [];
        _alarms = [];
        _widgets = [];
        Status = ConnectionStatus.NotConnected;
        StatusMessage = "Not running";

        _model.ServerChanged += OnServerChanged;
        _model.Configs.ListChanged += OnConfigsChanged;
        _server.Joined += OnPageJoined;
        _server.Received += OnPageMessage;
        if (_theme != null) _theme.ValueChanged += OnThemeValueChanged;
        if (_obs != null) _obs.StatusChanged += OnObsStatusChanged;

        _timer = new DispatcherTimer { Interval = Tick };
        _timer.Tick += OnTick;
        _timer.Start();

        ListenToConfig();
        if (_model.IsEnabled) Start();
        if (_microphones != null) _microphones.ExtraInputs = WantedInputs;
    }



    // public api



    // a canvas's address, for OBS (127.0.0.1 rather than localhost: browsers may try IPv6 first, which isn't served)
    public static string CanvasUrlOf(int port, string canvas) => $"http://127.0.0.1:{port}/canvas/{Uri.EscapeDataString(canvas)}";



    // whether an address is one of this server's canvases (as CanvasUrlOf gives it, or with localhost)
    public static bool IsCanvasUrl(int port, string url) =>
        new[] { "127.0.0.1", "localhost" }.Any(host => url.Trim().StartsWith($"http://{host}:{port}/canvas/", StringComparison.OrdinalIgnoreCase));



    // the page for an address: a canvas's (/canvas/<name>), or a widget's in its frame (/widget/<id>); null: none
    private static string? PageFor(string path) =>
        path.StartsWith("/canvas/") ? CanvasPage.Html : path.StartsWith("/widget/") ? WidgetPage.Html : null;



    // what a page's connection is called (WidgetServer's name for it): a widget's by its id (so renaming or moving it
    // doesn't reload its frame), a canvas's by its name
    private static string KeyOf(WidgetModel widget, int region = 0) => "widget/" + FrameId(widget, region);
    private static string FrameId(WidgetModel widget, int region) => region == 0 ? widget.Id : $"{widget.Id}.{region}"; // a region's page: <id>.<region>
    private static string KeyOf(CanvasModel canvas) => "canvas/" + canvas.Name;



    // the server



    private void Start()
    {
        if (_server.TryStart(_model.Port, out var error))
        {
            SetStatus(ConnectionStatus.Connected, $"Running on port {_model.Port}");
            return;
        }

        SetStatus(ConnectionStatus.Failed, Capitalize(error));
        AppLog.WriteError($"can't start widget server ({error})");
    }



    // OBS just connected: its widget sources may have tried to load before the server was up (silent when it works;
    // the Refresh Widgets button / Widgets.RefreshInObsAsync do the same by hand)
    private void OnObsStatusChanged()
    {
        var connected = _obs!.IsConnected;
        if (connected && !_wasObsConnected && Status == ConnectionStatus.Connected)
        {
            var port = _model.Port;
            _ = _obs.TryRefreshBrowserSourcesAsync("refresh widgets in obs", url => IsCanvasUrl(port, url));
        }
        _wasObsConnected = connected;
    }



    private void OnServerChanged()
    {
        _server.Stop();
        SetStatus(ConnectionStatus.NotConnected, "Not running");
        if (_model.IsEnabled) Start();
    }



    private void SetStatus(ConnectionStatus status, string message)
    {
        Status = status;
        StatusMessage = message;
        StatusChanged?.Invoke();
    }



    // a page connected (on the server's thread): it gets everything
    private void OnPageJoined(string key) => Dispatcher.UIThread.Post(() => SendKey(key));



    // a page told us something (on the server's thread): an image party's image's shape, once it has loaded
    private void OnPageMessage(string key, string json) => Dispatcher.UIThread.Post(() =>
    {
        try
        {
            var message = JsonNode.Parse(json);
            if (message?["type"]?.GetValue<string>() != "aspect" || !key.StartsWith("widget/")
                || _config?.FindWidgetById(key["widget/".Length..]) is not ImagePartyWidget party) return;
            party.SetItemAspect(message["id"]!.GetValue<int>(), message["aspect"]!.GetValue<double>());
        }
        catch (Exception)
        {
            // not one of ours: ignored
        }
    });



    private static (byte[] Data, string Type)? ReadAsset(string path)
    {
        if (!AppPaths.TryResolveAsset(path, out var full, out _) || !File.Exists(full)) return null;

        try
        {
            var type = Path.GetExtension(full).ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".gif" => "image/gif",
                ".webp" => "image/webp",
                ".svg" => "image/svg+xml",
                ".mp4" or ".m4v" => "video/mp4",
                ".webm" => "video/webm",
                ".mov" => "video/quicktime",
                ".ogv" => "video/ogg",
                _ => "application/octet-stream",
            };
            return (File.ReadAllBytes(full), type);
        }
        catch (Exception)
        {
            return null;
        }
    }



    // what pages are told



    private void SendState(WidgetModel widget)
    {
        for (var region = 0; region < widget.RegionCount; region++) _server.Send(KeyOf(widget, region), StateOf(widget, region).ToJsonString());
    }



    // whatever page that is: a widget's state (found: false if it isn't in the config in use, so it shows nothing), or a
    // canvas's layout
    private void SendKey(string key)
    {
        if (key.StartsWith("canvas/"))
        {
            _server.Send(key, LayoutOf(_config?.FindCanvas(key["canvas/".Length..])).ToJsonString());
            return;
        }

        var frame = key.StartsWith("widget/") ? key["widget/".Length..].Split('.') : [];
        var widget = frame.Length > 0 ? _config?.FindWidgetById(frame[0]) : null;
        var region = frame.Length > 1 && int.TryParse(frame[1], out var r) ? r : 0;
        _server.Send(key, (widget == null || region >= widget.RegionCount ? new JsonObject { ["type"] = "state", ["found"] = false } : StateOf(widget, region)).ToJsonString());
    }



    private void SendAllStates()
    {
        foreach (var key in _server.OpenNames()) SendKey(key);
    }



    private void SendLayouts()
    {
        foreach (var key in _server.OpenNames().Where(k => k.StartsWith("canvas/"))) SendKey(key);
    }



    // a canvas's size and its widgets' frames, back first (so the front one is drawn last; a widget's regions in order):
    // each its frame's id (its widget's, ".<region>" after it for a later region), where its box is (x, y, width, height, turn).
    // A canvas that's off has no frames: nothing is drawn or run in it
    private static JsonObject LayoutOf(CanvasModel? canvas) => canvas == null ? new() { ["type"] = "layout", ["found"] = false } : new()
    {
        ["type"] = "layout",
        ["found"] = true,
        ["width"] = canvas.Width,
        ["height"] = canvas.Height,
        ["widgets"] = new JsonArray([.. canvas.Widgets.Reverse().Where(_ => !canvas.IsDisabled).SelectMany(w => Enumerable.Range(0, w.RegionCount).Select(region =>
        {
            var box = canvas.RectOf(w, region);
            return (JsonNode)new JsonObject { ["id"] = FrameId(w, region), ["x"] = box.X, ["y"] = box.Y, ["w"] = box.Width, ["h"] = box.Height, ["r"] = box.Rotation };
        }))]),
    };



    // a meter's Alarm region is drawn by its own page kind
    private JsonObject StateOf(WidgetModel widget, int region)
    {
        if (widget is MeterWidget alarm && region == MeterWidget.AlarmRegion)
            return new JsonObject
            {
                ["type"] = "state",
                ["found"] = true,
                ["kind"] = "MeterAlarm",
                ["disabled"] = widget.IsDisabled,
                ["hidden"] = widget.IsHidden,
                ["alertText"] = alarm.AlertText,
                ["color"] = alarm.Color,
                ["sirenUrl"] = AssetUrl(alarm.SirenImage),
                ["alarmMs"] = _alarms.TryGetValue(alarm, out var going) ? (_clock.Elapsed - going.Started).TotalMilliseconds : null,
            };
        return StateOf(widget);
    }



    private JsonObject StateOf(WidgetModel widget)
    {
        var state = new JsonObject
        {
            ["type"] = "state",
            ["found"] = true,
            ["kind"] = widget.Kind.ToString(),
            ["disabled"] = widget.IsDisabled,
            ["hidden"] = widget.IsHidden,
        };

        switch (widget)
        {
            case MicBounceWidget bounce:
                state["idleUrl"] = AssetUrl(bounce.IdleImage);
                state["talkingUrl"] = AssetUrl(bounce.TalkingImage);
                state["height"] = bounce.Height;
                state["smoothing"] = bounce.Smoothing;
                state["level"] = bounce.Level;
                state["isTalking"] = bounce.IsTalking;
                break;

            case WheelWidget wheel:
                state["slices"] = SlicesJson(WheelWidget.Slices(wheel.FilledOptions));
                state["rotation"] = wheel.Rotation;
                state["minTextSize"] = WheelMinTextSize();
                state["spin"] = wheel.Spinning is { Landed: false, Motion: not null } spinning ? SpinJson(spinning) : null;

                // a winner showing (a page opened, or OBS reloaded it, after the spin stopped)
                if (wheel.Spinning is { Landed: true, Motion: { } last } landed)
                    state["showing"] = new JsonObject
                    {
                        ["slices"] = SlicesJson(last.Slices),
                        ["winnerIndex"] = last.WinnerIndex,
                        ["elapsedMs"] = landed.ShownFor.TotalMilliseconds,
                        ["showMs"] = landed.ShowSeconds * 1000,
                        ["paused"] = landed.IsPaused,
                    };
                break;

            case PlinkoWidget plinko:
                var board = plinko.Board;
                state["board"] = new JsonObject
                {
                    ["pins"] = new JsonArray([.. board.Pins().SelectMany(p => new JsonNode[] { p.X, p.Y })]),
                    ["pinRadius"] = board.PinRadius,
                    ["ballRadius"] = board.BallRadius,
                    ["walls"] = new JsonArray([.. board.Drawn.Select(w => (JsonNode)new JsonArray(w.X1, w.Y1, w.X2, w.Y2))]),
                    ["buckets"] = new JsonArray([.. board.Buckets.Select(b => (JsonNode)new JsonObject
                        { ["text"] = b.Text, ["label"] = b.Shown, ["color"] = b.Color, ["left"] = b.Left, ["right"] = b.Right })]),
                    ["bucketTop"] = board.BucketTop,
                    ["floor"] = board.Floor,
                    ["bounds"] = new JsonArray(board.Left, board.Top, board.Right, board.Bottom),
                    ["resultY"] = board.ResultY,
                    ["labelMax"] = PlinkoBoard.LabelMax,
                    ["labelMin"] = PlinkoBoard.LabelMin,
                };
                state["frame"] = FrameJson(plinko.Frame());
                break;

            case DiceWidget dice:
                state["roll"] = dice.Rolling is { Motion: not null } rolling ? DiceJson(rolling) : null;
                break;

            case ImagePartyWidget party:
                state["canvas"] = new JsonArray(party.AreaWidth, party.AreaHeight);
                state["items"] = new JsonArray([.. party.Frame().Select(i => (JsonNode)new JsonObject
                    { ["id"] = i.Id, ["url"] = AssetUrl(i.Path), ["w"] = i.Width, ["h"] = i.Height })]);
                state["frame"] = PartyJson(party);
                break;

            case MeterWidget meter:
                state["level"] = meter.Level;
                state["steps"] = meter.Steps;
                state["title"] = meter.ShownTitle;
                state["titleFont"] = meter.TitleFont;
                state["color"] = meter.Color;
                break;

            case ClipWidget clip:
                // sent once its start delay is over (Twitch's player starts as soon as it has it)
                state["clip"] = clip.Playing is { } play && play.Elapsed >= TimeSpan.Zero ? new JsonObject { ["id"] = play.Clip.Id, ["run"] = play.Id } : null;
                break;

            case AlertWidget alert:
                state["alert"] = alert.Showing is { } shown ? AlertJson(shown) : null;
                break;
        }
        return state;
    }



    // where an image party's items are (id, x, y, flattened)
    private static JsonObject PartyJson(ImagePartyWidget party) => new()
    {
        ["type"] = "party",
        ["items"] = new JsonArray([.. party.Frame().SelectMany(i => new JsonNode[] { i.Id, Math.Round(i.X, 1), Math.Round(i.Y, 1) })]),
    };



    // the balls (id, x, y, colour, flattened), how faded they are, each bucket's count, the result showing
    private static JsonObject FrameJson(PlinkoFrame frame) => new()
    {
        ["type"] = "plinko",
        ["balls"] = new JsonArray([.. frame.Balls.SelectMany(b => new JsonNode?[] { b.Id, Math.Round(b.X, 3), Math.Round(b.Y, 3), b.Color })]),
        ["alpha"] = frame.Alpha,
        ["counts"] = new JsonArray([.. frame.Counts.Select(c => (JsonNode)c)]),
        ["result"] = frame.Result is { } result ? new JsonObject { ["text"] = result.Text, ["color"] = result.Color, ["alpha"] = Math.Round(result.Alpha, 3) } : null,
    };



    // a roll: the board, every die's shape (once per number of sides: its corners, and each face's corners, number and
    // directions), each die's numbers and path (x, y, height and turn, flattened, every DiceMotion.SampleSeconds), how
    // far in it is. A complex die has no shape: its two parts (corners, each edge's number, the edge it lands on, when) and its
    // tumble instead (its path's turn is each part's turn and how far through its tumble it is).
    // The page works out where each die is and how it's turned the same way DiceWidget.Frame does
    private static JsonObject DiceJson(DiceRun run)
    {
        var motion = run.Motion!;
        static JsonArray Vector(V3 v) => [Math.Round(v.X, 4), Math.Round(v.Y, 4), Math.Round(v.Z, 4)];
        var shapes = new JsonObject();
        foreach (var shape in motion.Dice.Where(d => d.Faces.Complex == null).Select(d => d.Shape).Distinct())
            shapes[shape.Sides.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new JsonObject
            {
                ["mesh"] = shape.IsMesh,
                ["glyph"] = shape.Glyph,
                ["smooth"] = shape.SmoothRim,
                ["size"] = Math.Round(shape.Size, 4),
                ["vertices"] = new JsonArray([.. shape.Vertices.Select(v => (JsonNode)Vector(v))]),
                ["faces"] = new JsonArray([.. shape.Faces.Select(f => (JsonNode)new JsonObject
                {
                    ["corners"] = new JsonArray([.. f.Corners.Select(c => (JsonNode)c)]),
                    ["label"] = f.Label,
                    ["center"] = Vector(f.Center),
                    ["normal"] = Vector(f.Normal),
                    ["right"] = Vector(f.Right),
                    ["up"] = Vector(f.Up),
                    ["size"] = Math.Round(f.Size, 4),
                })]),
            };

        return new()
        {
            ["run"] = run.Id,
            ["board"] = new JsonArray(run.BoardWidth, run.BoardHeight),
            ["dieSize"] = run.DieSize,
            ["shapes"] = shapes,
            ["dice"] = new JsonArray([.. motion.Dice.Select(d => (JsonNode)new JsonObject
            {
                ["shape"] = d.Shape.Sides,
                ["negative"] = d.Faces.IsNegative,
                ["color"] = DiceWidget.ColorFor(d.Faces, d.Color, run.Color),
                ["numberColor"] = DiceWidget.ColorFor(d.Faces, d.NumberColor, run.NumberColor),
                // only the faces that don't say their own number (the rest the page writes itself)
                ["texts"] = new JsonObject([.. d.Faces.Labels.Keys
                    .Select(l => KeyValuePair.Create(l.ToString(System.Globalization.CultureInfo.InvariantCulture), (JsonNode?)d.Faces.TextOf(l)))]),
                ["bigText"] = d.BigText,
                ["big"] = d.IsBig,
                ["startMs"] = d.Start * 1000, // thrown then (an extra one: after the rest landed), landed at endMs
                ["endMs"] = d.End * 1000,
                ["droppedMs"] = d.DroppedAt * 1000, // it fades from then: rerolled, not kept, the worse of two (null: it counts)
                ["reversed"] = d.IsReversed, // a taken-away one: its path runs backward, it fades in
                ["cut"] = d.Cut is { } cut ? new JsonArray(Math.Round(cut.Normal.X, 5), Math.Round(cut.Normal.Y, 5), Math.Round(cut.Normal.Z, 5), Math.Round(cut.Offset, 5)) : null,
                ["share"] = Math.Abs(d.Portion), // a part complex die keeps this much of its drawn width, cut across at cutAngle
                ["cutAngle"] = Math.Round(d.CutAngle, 4),
                ["complex"] = d.Faces.Complex is { } complex ? ComplexJson(complex) : null,
                ["path"] = new JsonArray([.. d.Path.Select((v, i) => (JsonNode)Math.Round(v, i % DieRoll.Stride < 3 ? 2 : 4))]),
            })]),
            ["sampleMs"] = DiceMotion.SampleSeconds * 1000,
            ["lengthMs"] = motion.Seconds * 1000,
            ["showMs"] = run.ShowSeconds * 1000,
            ["total"] = run.ShowTotal && motion.WantsTotal ? motion.TotalText : null,
            ["elapsedMs"] = run.Elapsed.TotalMilliseconds,
            ["paused"] = run.IsPaused, // frozen there until it's sent again
        };
    }



    // a complex die's two parts and its tumble
    private static JsonObject ComplexJson(ComplexFaces complex)
    {
        static JsonObject Part(DicePart part) => new()
        {
            ["corners"] = new JsonArray([.. part.Shape.Corners.Select(c => (JsonNode)new JsonArray(Math.Round(c.X, 4), Math.Round(c.Y, 4)))]),
            ["numbers"] = new JsonArray([.. Enumerable.Range(0, part.Edges).Select(e => (JsonNode)part.Number(e))]),
            ["landed"] = part.Landed,
            ["settleMs"] = Math.Round(part.SettleSeconds * 1000),
        };
        return new()
        {
            ["real"] = Part(complex.Real),
            ["imaginary"] = Part(complex.Imaginary),
            ["tumbles"] = new JsonArray([.. complex.Tumbles.Select(n => (JsonNode)n)]),
            ["yaw"] = Math.Round(complex.Yaw, 4),
            ["spin"] = Math.Round(complex.Spin, 4),
            ["color"] = Duoprism.ImaginaryColor,
        };
    }



    private static JsonObject SpinJson(WheelRun run)
    {
        var spin = run.Motion!;
        return new()
        {
            ["type"] = "spin",
            ["from"] = spin.From,
            ["to"] = spin.To,
            ["lengthMs"] = spin.Length.TotalMilliseconds,
            ["elapsedMs"] = run.Elapsed.TotalMilliseconds,
            ["paused"] = run.IsPaused, // frozen there until it's sent again
            ["slices"] = SlicesJson(spin.Slices),
            ["winnerIndex"] = spin.WinnerIndex,
            ["showMs"] = run.ShowSeconds * 1000,
        };
    }



    // an alert showing: what it shows, how, and when it starts (the page's clock and the app's are the PC's, so the
    // picture and the app's sound start together). Paused: where it's stopped (sent again with a later start once it's resumed)
    private static JsonObject AlertJson(AlertRun run)
    {
        var (fadeIn, fadeOut) = run.Fades();
        return new()
        {
            ["run"] = run.Id,
            ["url"] = AssetUrl(run.File),
            ["video"] = run.IsVideo,
            ["text"] = run.Text,
            ["fontSize"] = run.FontSize,
            ["color"] = run.TextColor,
            ["mediaWidth"] = run.MediaWidth,
            ["lengthMs"] = run.Length * 1000,
            ["fadeInMs"] = fadeIn * 1000,
            ["fadeOutMs"] = fadeOut * 1000,
            ["startAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (long)(run.Position * 1000),
            ["pausedMs"] = run.IsPaused ? run.Position * 1000 : null,
        };
    }



    private static JsonArray SlicesJson(IEnumerable<WheelSlice> slices) =>
        [.. slices.Select(s => (JsonNode)new JsonObject { ["text"] = s.Text, ["label"] = s.Shown, ["color"] = s.Color, ["start"] = s.Start, ["end"] = s.End })];



    // the Themes tab's smallest slice text (Sizes.axaml WheelMinTextSize), a % of the wheel's radius
    private static double WheelMinTextSize() =>
        Avalonia.Application.Current is { } app && Avalonia.Controls.ResourceNodeExtensions.TryFindResource(app, "WheelMinTextSize", out var found)
        && found is double size ? size : 4;



    // a theme number changed: the wheels' pages draw with the new min text size
    private void OnThemeValueChanged(string key)
    {
        if (key == "WheelMinTextSize") SendAllStates();
    }



    // a path inside Assets/ as the server's address for it (empty stays empty)
    private static string AssetUrl(string path) =>
        path.Trim() == "" ? "" : "/asset/" + string.Join("/", path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));



    // listening to the config in use and its widgets



    private void OnConfigsChanged()
    {
        ListenToConfig();
        SendAllStates();
    }



    private void ListenToConfig()
    {
        if (_config != null)
        {
            _config.WidgetAdded -= OnWidgetAdded;
            _config.WidgetRemoved -= OnWidgetRemoved;
            _config.LayoutChanged -= OnLayoutChanged;
        }
        foreach (var widget in _widgets.ToList()) Forget(widget);

        _config = _model.Config;
        if (_config == null) return;

        _config.WidgetAdded += OnWidgetAdded;
        _config.WidgetRemoved += OnWidgetRemoved;
        _config.LayoutChanged += OnLayoutChanged;
        foreach (var widget in _config.Widgets) Listen(widget);
    }



    // its frame is made by its canvas's new layout (sent by LayoutChanged), and its page gets its state when it connects
    private void OnWidgetAdded(WidgetModel widget)
    {
        Listen(widget);
        UpdateAlarms(); // an alarm added for a full meter goes off
    }



    // its frame goes with its canvas's new layout; a page of it still open shows nothing
    private void OnWidgetRemoved(WidgetModel widget)
    {
        Forget(widget);
        UpdateAlarms(); // an alarm's meter removed: it stops
        for (var region = 0; region < widget.RegionCount; region++)
            _server.Send(KeyOf(widget, region), new JsonObject { ["type"] = "state", ["found"] = false }.ToJsonString());
    }



    private void OnLayoutChanged() => SendLayouts();



    private void Listen(WidgetModel widget)
    {
        _widgets.Add(widget);
        widget.SettingsChanged += OnSettingsChanged;
        widget.NameChanged += OnNameChanged;
        if (widget is MicBounceWidget bounce) bounce.LiveChanged += OnLiveChanged;
        if (widget is QueueWidget queue)
        {
            queue.RunStarted += OnRunStarted;
            queue.RunEnded += OnRunEnded;
            queue.PausedChanged += OnPausedChanged;
        }
        if (widget is ImagePartyWidget party)
        {
            party.ItemsChanged += OnPartyItemsChanged;
            ReadShapes(party);
        }
        if (widget is ClipWidget clip) clip.ClipRequested += OnClipRequested;
        if (widget is QueueWidget { Current: { } running }) OnRunStarted(running); // one that started before it was listened to
        if (widget is MeterWidget) UpdateAlarms(); // one that was full in the config used before
    }



    private void Forget(WidgetModel widget)
    {
        _widgets.Remove(widget);
        widget.SettingsChanged -= OnSettingsChanged;
        widget.NameChanged -= OnNameChanged;
        if (widget is MicBounceWidget bounce) bounce.LiveChanged -= OnLiveChanged;
        if (widget is ImagePartyWidget party) party.ItemsChanged -= OnPartyItemsChanged;
        if (widget is ClipWidget clip) clip.ClipRequested -= OnClipRequested;
        if (widget is MeterWidget meter) StopAlarm(meter);
        if (widget is QueueWidget queue)
        {
            queue.RunStarted -= OnRunStarted;
            queue.RunEnded -= OnRunEnded;
            queue.PausedChanged -= OnPausedChanged;
            if (queue.Current is { } running) StopTiming(running);
            if (queue is PlinkoWidget plinko) _plinkos.Remove(plinko);
            queue.Clear(); // nothing drives it any more: what it had ends (so nothing waits on it for ever)
        }
    }



    // the events say which widget only by firing, so every widget's page is told again (cheap: a few small messages)
    private void OnSettingsChanged()
    {
        UpdateAlarms(); // before the states, which say how far in the alarm is
        SendAllStates();
    }
    private void OnNameChanged() // a meter's title can be its name, and an alarm finds its meter by name
    {
        UpdateAlarms();
        SendAllStates();
    }



    private void OnLiveChanged()
    {
        foreach (var bounce in _widgets.OfType<MicBounceWidget>())
            _server.Send(KeyOf(bounce), new JsonObject { ["type"] = "live", ["level"] = bounce.Level, ["isTalking"] = bounce.IsTalking }.ToJsonString());
    }



    // mic bounce: each widget's input level, 50 times a second



    // the inputs the config in use's Mic Bounce widgets listen to (the MicrophoneManager asks)
    private IEnumerable<string> WantedInputs() =>
        _widgets.OfType<MicBounceWidget>().Where(b => !b.IsDisabled && b.Microphone != null).Select(b => b.Microphone!).ToList();



    private void OnTick(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed;
        var elapsed = (now - _lastTick).TotalMilliseconds;
        _lastTick = now;

        foreach (var bounce in _widgets.OfType<MicBounceWidget>().ToList())
        {
            var level = bounce.IsDisabled || bounce.Microphone == null || _microphones == null ? MicrophoneManager.Silence : _microphones.LevelOf(bounce.Microphone);
            bounce.Update(level, elapsed);
        }

        StepPlinkos(elapsed / 1000);
        StepParties(elapsed / 1000);
    }



    // image parties: each one with items moves on (hidden too: it still runs, corners and all; not while off), its pages
    // get them



    private void StepParties(double seconds)
    {
        foreach (var party in _widgets.OfType<ImagePartyWidget>().Where(p => !p.IsDisabled && p.Items.Count > 0).ToList())
        {
            party.Step(seconds);
            _server.Send(KeyOf(party), PartyJson(party).ToJsonString());
        }
    }



    private void OnPartyItemsChanged()
    {
        foreach (var party in _widgets.OfType<ImagePartyWidget>()) ReadShapes(party);
    }



    // each image's shape from its file (once per path; a missing file stays square)
    private readonly Dictionary<string, double?> _shapes = [];

    private void ReadShapes(ImagePartyWidget party)
    {
        foreach (var item in party.Items)
        {
            if (!_shapes.TryGetValue(item.Path, out var aspect))
            {
                aspect = null;
                try
                {
                    if (AppPaths.TryResolveAsset(item.Path, out var full, out _) && File.Exists(full))
                    {
                        using var bitmap = new Avalonia.Media.Imaging.Bitmap(full);
                        if (bitmap.PixelSize.Width > 0) aspect = (double)bitmap.PixelSize.Height / bitmap.PixelSize.Width;
                    }
                }
                catch (Exception)
                {
                    // not an image it can read: stays square
                }
                if (aspect != null) _shapes[item.Path] = aspect;
            }
            if (aspect is { } known) party.SetItemAspect(item.Id, known);
        }
    }



    // queues: the run each one has going



    // a run started (or was there when its widget was listened to): its widget's pages are told, and it's timed
    private void OnRunStarted(WidgetRun run)
    {
        switch (run)
        {
            case WheelRun spin when Owner(run) is WheelWidget wheel:
                _server.Send(KeyOf(wheel), SpinJson(spin).ToJsonString());
                Time(run, ct => RunSpinAsync(wheel, spin, ct));
                break;

            case PlinkoRun drop when Owner(run) is PlinkoWidget plinko:
                var setup = drop.Setup;
                var (pin, win) = Sounds($"plinko '{plinko.Name}'", setup.OutputDevice, (setup.Pin.Path, setup.Pin.Volume, "pin"), (setup.Win.Path, setup.Win.Volume, "win"));
                _plinkos[plinko] = new(pin, win);
                SendState(plinko);
                break;

            case DiceRun roll when Owner(run) is DiceWidget dice:
                SendState(dice);
                Time(run, ct => RunDiceAsync(dice, roll, ct));
                break;

            case ClipRun clip when Owner(run) is ClipWidget widget:
                Time(run, ct => RunClipAsync(widget, clip, ct));
                break;

            case AlertRun alert when Owner(run) is AlertWidget widget:
                Time(run, ct => RunAlertAsync(widget, alert, ct));
                break;
        }
    }



    // a widget paused or resumed: its running one's sound stops or goes on, its pages freeze or go on from there (a spin,
    // an alert; a plinko board just isn't stepped, a clip plays on)
    private void OnPausedChanged()
    {
        foreach (var (run, sound) in _alertSounds)
        {
            if (run.IsPaused) sound.Pause();
            else sound.Resume();
        }
        SendAllStates();
    }



    // waits until a run's clock gets to that point (its clock stops while its widget is paused, so this waits longer)
    private static async Task WaitUntilAsync(WidgetRun run, TimeSpan at, CancellationToken ct)
    {
        for (var left = at - run.Elapsed; left > TimeSpan.Zero; left = at - run.Elapsed)
            await Task.Delay(run.IsPaused ? PausedPoll : left, ct);
    }



    // it ended (finished, skipped, removed with its widget): its timing and sound stop
    private void OnRunEnded(WidgetRun run, Scripting.RunOutcome outcome) => StopTiming(run);



    private void StopTiming(WidgetRun run)
    {
        if (_timings.Remove(run, out var timing)) timing.Cancel();
        if (run is AlertRun alert && _alertSounds.Remove(alert, out var sound)) sound.Stop();
    }



    private void Time(WidgetRun run, Func<CancellationToken, Task> timing)
    {
        var cancel = new CancellationTokenSource();
        _timings[run] = cancel;
        _ = timing(cancel.Token);
    }



    // the queue widget a run is running on
    private QueueWidget? Owner(WidgetRun run) => _widgets.OfType<QueueWidget>().FirstOrDefault(w => w.Current == run);



    // wheel: ticks as each slice passes, the win sound once it stops (it lands, showing its winner), then once the
    // winner has shown for its time it's finished



    private async Task RunSpinAsync(WheelWidget wheel, WheelRun run, CancellationToken ct)
    {
        try
        {
            var spin = run.Motion!;
            var (tick, win) = Sounds($"wheel '{wheel.Name}'", run.OutputDevice, (run.Tick.Path, run.Tick.Volume, "tick"), (run.Win.Path, run.Win.Volume, "win"));

            foreach (var at in WheelWidget.TickTimes(spin, MinTickGap))
            {
                await WaitUntilAsync(run, at, ct);
                tick?.Invoke();
            }

            await WaitUntilAsync(run, spin.Length, ct);
            win?.Invoke();
            wheel.Land(run);
            await WaitUntilAsync(run, spin.Length + TimeSpan.FromSeconds(run.ShowSeconds), ct);
            _timings.Remove(run);
            wheel.Finish(run);
        }
        catch (OperationCanceledException)
        {
            // skipped, the wheel stopped being in use, or the app is closing
        }
    }



    // dice: a hit sound each time they hit the table, an edge or each other (at most once every MinTickGap), the land
    // sound once they stop (they land, showing their numbers), then once those have shown for their time it's finished



    private async Task RunDiceAsync(DiceWidget dice, DiceRun run, CancellationToken ct)
    {
        try
        {
            if (run.Motion is not { } motion)
            {
                _timings.Remove(run);
                dice.Finish(run, StreamAssist.Scripting.RunOutcome.Skipped); // its physics failed (logged)
                return;
            }
            var (hit, land) = Sounds($"dice '{dice.Name}'", run.OutputDevice, (run.Hit.Path, run.Hit.Volume, "hit"), (run.Land.Path, run.Land.Volume, "land"));

            TimeSpan? last = null;
            foreach (var at in motion.Hits)
            {
                if (last is { } before && at - before < MinTickGap) continue;
                last = at;
                await WaitUntilAsync(run, at, ct);
                hit?.Invoke();
            }

            var length = TimeSpan.FromSeconds(motion.Seconds);
            await WaitUntilAsync(run, length, ct);
            if (motion.Dice.Count > 0) land?.Invoke(); // no dice thrown (0d6): no sound, its total just shows
            dice.Land(run);
            await WaitUntilAsync(run, length + TimeSpan.FromSeconds(run.ShowSeconds), ct);
            _timings.Remove(run);
            dice.Finish(run);
        }
        catch (OperationCanceledException)
        {
            // skipped, the widget stopped being in use, or the app is closing
        }
    }



    // a widget's two sounds (empty paths: the built-in tick and chime), each null if it's silent or can't play
    // (checked once: a missing file or device is said once, then that sound is left out)
    private static (Action? Tick, Action? Win) Sounds(string who, string device, (string Path, double Volume, string What) tick, (string Path, double Volume, string What) win)
    {
        if ((tick.Volume > 0 || win.Volume > 0) && !AudioHelper.TryGetDeviceByString(device, out _)) return (null, null);

        Action? Player((string Path, double Volume, string What) sound, Func<WaveStream> builtIn)
        {
            if (sound.Volume <= 0) return null;
            if (sound.Path == "") return () => AudioHelper.TryOpenWave(builtIn(), (float)sound.Volume, device)?.Start(() => { });

            if (!AppPaths.TryResolveAsset(sound.Path, out var full, out var error) || !File.Exists(full))
            {
                AppLog.WriteError($"{who} can't play its {sound.What} sound '{sound.Path}' ({(error == "" ? "no such file" : error)})");
                return null;
            }
            return () => AudioHelper.TryOpenSound(sound.Path, (float)sound.Volume, device)?.Start(() => { });
        }

        return (Player(tick, WheelSounds.Tick), Player(win, WheelSounds.Chime));
    }



    // meter alarms: each one going off (on, in use) while its meter (on) is full, its sound looping until it isn't



    // when it started (the page flashes from then, in step with the sound) and what it plays, so a change of sound
    // starts it again
    private sealed record MeterAlarm(TimeSpan Started, SoundPlayback? Sound, string SoundKey);



    // whether a meter's alarm should be going: in use, on and full
    private bool IsGoingOff(MeterWidget meter) => _widgets.Contains(meter) && meter is { IsDisabled: false, IsFull: true };



    private void UpdateAlarms()
    {
        var stopped = _alarms.Keys.Where(a => !IsGoingOff(a)).ToList();
        foreach (var alarm in stopped) StopAlarm(alarm);
        var started = new List<MeterWidget>();
        foreach (var alarm in _widgets.OfType<MeterWidget>().Where(IsGoingOff))
        {
            var key = $"{alarm.AlarmSound}|{alarm.AlarmVolume}|{alarm.OutputDevice}";
            if (_alarms.TryGetValue(alarm, out var going) && going.SoundKey == key) continue;

            StopAlarm(alarm);
            var sound = OpenAlarm(alarm);
            _alarms[alarm] = new(_clock.Elapsed, sound, key);
            sound?.Start(() => { });
            started.Add(alarm);
        }

        // a level change only fires its meter's events: the alarms' pages are told here
        foreach (var alarm in stopped.Concat(started).Distinct().Where(_widgets.Contains)) SendState(alarm);
    }



    private void StopAlarm(MeterWidget alarm)
    {
        if (!_alarms.Remove(alarm, out var going)) return;
        going.Sound?.Stop();
    }



    // its sound, looped (null if it's silent or can't play, said each time it starts)
    private static SoundPlayback? OpenAlarm(MeterWidget alarm)
    {
        if (alarm.AlarmVolume <= 0) return null;

        WaveStream wave;
        if (alarm.AlarmSound == "") wave = MeterSounds.Alarm();
        else
        {
            if (!AppPaths.TryResolveAsset(alarm.AlarmSound, out var full, out var error) || !File.Exists(full))
            {
                AppLog.WriteError($"meter '{alarm.Name}' can't play its alarm sound '{alarm.AlarmSound}' ({(error == "" ? "no such file" : error)})");
                return null;
            }
            try
            {
                wave = AudioHelper.OpenFile(full);
            }
            catch (Exception ex)
            {
                AppLog.WriteError($"meter '{alarm.Name}' can't play its alarm sound '{alarm.AlarmSound}' ({ex.Message})");
                return null;
            }
        }

        var samples = new NAudio.Wave.SampleProviders.VolumeSampleProvider(new LoopSamples(wave)) { Volume = (float)alarm.AlarmVolume };
        return AudioHelper.TryOpenSamples(samples, wave, alarm.OutputDevice);
    }



    // plinko: stepping the boards with a drop running



    // a drop's sounds (checked when it starts), and when a pin tick last played (at most once every MinTickGap, so
    // many balls aren't a wall of noise)
    private sealed class PlinkoSounds(Action? pin, Action? win)
    {
        public Action? Pin { get; } = pin;
        public Action? Win { get; } = win;
        public TimeSpan? LastPin { get; set; } // null: not yet (TimeSpan.MinValue would overflow when subtracted)
    }



    // each running drop moves on, its pages get the balls; once it's done they get that once more, and it's let go
    private void StepPlinkos(double seconds)
    {
        var now = _clock.Elapsed;
        foreach (var (plinko, sounds) in _plinkos.ToList())
        {
            if (plinko.IsPaused) continue; // its balls stay where they are
            var (pins, wins) = plinko.Step(seconds);
            if (pins > 0 && sounds.Pin != null && (sounds.LastPin is not { } pin || now - pin >= MinTickGap))
            {
                sounds.Pin();
                sounds.LastPin = now;
            }
            if (wins > 0) sounds.Win?.Invoke();

            _server.Send(KeyOf(plinko), FrameJson(plinko.Frame()).ToJsonString());
            if (!plinko.IsBusy) _plinkos.Remove(plinko);
        }
    }



    // clips: each one finished after its length



    // a clip box's Add to Queue: a random clip of that channel (asked of Twitch, so on its own), then queued. Twitch not
    // reached: the chatbot said why; none that fit: said here (a channel was named that has none)
    private async void OnClipRequested(ClipWidget clip, string channel)
    {
        if (GlobalContext.ChatbotManager is not { } chatbot)
        {
            AppLog.WriteError($"can't play a clip on '{clip.Name}', twitch not set up");
            return;
        }

        var (ok, picked, name) = await ClipPicker.TryPickAsync(chatbot, clip, channel, CancellationToken.None);
        if (!ok) return;
        if (picked == null)
        {
            AppLog.WriteError($"can't play a clip on '{clip.Name}', '{name}' has no clips{(clip.MaxClipSeconds is { } max ? $" up to {max} s" : "")}");
            return;
        }
        clip.TryQueueClip(picked, "");
    }



    // the clip shows for its length, plus a moment for Twitch's player to load, then it's finished (the next one plays)
    private async Task RunClipAsync(ClipWidget clip, ClipRun run, CancellationToken ct)
    {
        try
        {
            await WaitUntilAsync(run, TimeSpan.Zero, ct); // its start delay
            SendState(clip);
            await Task.Delay(TimeSpan.FromSeconds(run.Clip.Seconds + ClipWidget.LoadSeconds), ct);
            _timings.Remove(run);
            clip.Finish(run);
        }
        catch (OperationCanceledException)
        {
            // skipped, the widget stopped being in use, or the app is closing
        }
    }



    // alerts: its length (its video's if it stretches to it), its sound started with the picture, then finished



    private async Task RunAlertAsync(AlertWidget widget, AlertRun run, CancellationToken ct)
    {
        SoundPlayback? waiting = null; // opened, not started yet: freed if the alert ends before it shows
        try
        {
            var full = Resolve(run.File);
            if (run.StretchToVideo && run.IsVideo && full != null)
            {
                var length = await Task.Run(() => AlertMedia.LengthOf(full), ct);
                if (length is { } seconds) widget.SetLength(run, seconds);
                else AppLog.WriteWarning($"alert '{widget.Name}' can't read the length of '{run.File}', showing it for {run.Seconds:0.##} s");
            }
            SendState(widget);

            waiting = await Task.Run(() => OpenAlertSound(widget, run, full), ct);
            var showsAt = TimeSpan.FromSeconds(AlertWidget.LeadSeconds);
            await WaitUntilAsync(run, showsAt, ct);
            ct.ThrowIfCancellationRequested();
            if (waiting is { } sound)
            {
                waiting = null;
                _alertSounds[run] = sound;
                sound.Start(() => _alertSounds.Remove(run));
            }

            await WaitUntilAsync(run, showsAt + TimeSpan.FromSeconds(run.Length), ct);
            _timings.Remove(run);
            widget.Finish(run);
        }
        catch (OperationCanceledException)
        {
            // skipped, the widget stopped being in use, or the app is closing
            waiting?.Stop();
        }
    }



    // its Sound file, or its video's own sound, faded with it (null for none; one that can't play is logged)
    private static SoundPlayback? OpenAlertSound(AlertWidget widget, AlertRun run, string? video)
    {
        if (run.Volume <= 0) return null;

        WaveStream? wave = null;
        if (run.Sound != "")
        {
            if (Resolve(run.Sound) is not { } full)
            {
                AppLog.WriteError($"alert '{widget.Name}' can't play its sound '{run.Sound}' (no such file)");
                return null;
            }
            try
            {
                wave = AudioHelper.OpenFile(full);
            }
            catch (Exception)
            {
                AppLog.WriteError($"alert '{widget.Name}' can't play its sound '{run.Sound}'");
                return null;
            }
        }
        else if (run.IsVideo && video != null)
        {
            var (opened, error) = AlertMedia.OpenVideoSound(video);
            if (error != "") AppLog.WriteError($"alert '{widget.Name}' can't play the sound of '{run.File}' ({error})");
            wave = opened;
        }

        return wave == null ? null : AudioHelper.TryOpenSamples(new AlertFade(wave.ToSampleProvider(), run, (float)run.Volume), wave, run.OutputDevice);
    }



    // a path inside Assets/ as the file on the PC, null if it isn't there
    private static string? Resolve(string path) =>
        path.Trim() != "" && AppPaths.TryResolveAsset(path, out var full, out _) && File.Exists(full) ? full : null;



    private static string Capitalize(string text) => text == "" ? text : char.ToUpperInvariant(text[0]) + text[1..];



    // disposal



    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTick;
        _model.ServerChanged -= OnServerChanged;
        _model.Configs.ListChanged -= OnConfigsChanged;
        if (_theme != null) _theme.ValueChanged -= OnThemeValueChanged;
        if (_obs != null) _obs.StatusChanged -= OnObsStatusChanged;
        _server.Joined -= OnPageJoined;
        _server.Received -= OnPageMessage;
        if (_config != null)
        {
            _config.WidgetAdded -= OnWidgetAdded;
            _config.WidgetRemoved -= OnWidgetRemoved;
            _config.LayoutChanged -= OnLayoutChanged;
        }
        foreach (var widget in _widgets.ToList()) Forget(widget);
        foreach (var timing in _timings.Values) timing.Cancel();
        _timings.Clear();
        foreach (var sound in _alertSounds.Values.ToList()) sound.Stop();
        _alertSounds.Clear();
        foreach (var alarm in _alarms.Keys.ToList()) StopAlarm(alarm);
        if (_microphones != null) _microphones.ExtraInputs = null;
        _server.Dispose();
    }
}
