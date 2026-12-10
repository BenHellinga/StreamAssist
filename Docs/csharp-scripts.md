# C# scripts

Any binding (a key, a chat command, a redeem, an alert, a dock button, a Scripts tab script) can run C# instead of
blocks. This page is how to write them. The examples at the end are real scripts from `Config/Scripts`.

## Getting started

1. Select the binding, press **Switch to C#** in the bottom panel.
2. Press **Open in VS Code**. It opens the scripts folder at this binding's file (`Config/Scripts/<id>.cs`).
   You need VS Code's **C#** extension for autocomplete and red squiggles.
3. Write the script and **save**. The app compiles it a moment later; the bottom panel's **Output** says
   `compiled`, or lists each error with its line.
4. Press **Test** to run it with the values in the Parameters list, or trigger it for real.

Switching back to Blocks keeps the script (and switching to C# keeps the blocks): only the one picked runs.

A new script looks like this:

```csharp
// Chat command: !hello (written by the app)
namespace Scripts.Abc123def456;

public sealed partial class Script : StreamAssistScript
{
    /// <summary>When it's triggered (P has what triggered it, e.g. P.user).</summary>
    public override async Task RunAsync()
    {
    }
}
```

- **The first line** is written by the app and kept up to date (it's the name errors are logged under). Leave it.
- **The namespace** keeps each script apart. Leave it too.
- **`partial`** is needed: the app writes the rest of the class, its parameters (`P`), in
  `Config/Scripts/Generated/<id>.cs`. Don't edit that file, it's rewritten.
- **One class per file** extends `StreamAssistScript`. You can add other classes, methods and fields beside it.
- **`RunAsync`** runs when the trigger fires. Keys, mouse buttons, controller buttons and microphones also have
  **`OnReleasedAsync`**, which runs when it's let go (a key's script comes with it already written).

## Parameters

**`P`** is what triggered the run, each as its kind: type `P.` and autocomplete lists them, with what each one is.
They're the ones in the bottom panel's Parameters list (the same names the blocks' `{name}` uses), including what a
chat command's Parse Parameter blocks read.

```csharp
var user = P.user;             // text ("" if it's missing)
var next = P.cost + 1;         // a redeem's cost is a number already
if (P.isModerator) { ... }     // true / false
```

A number that's missing or isn't one is an error naming it (`parameter 'cost' isn't a whole number ('abc')`). `P` is
written when the binding is shown in the bottom panel (and when its list changes, e.g. a Parse Parameter added), so
open it there once after changing the chat command around it.

**`Parameters`** has the same values as text, for a name you only know while running:

```csharp
var amount = Parameters.Get("amount", "1"); // "" or your own fallback if it's missing
var target = Parameters["target"];          // a missing one is an error
if (Parameters.Contains("input")) { ... }
```

Both are **read-only**: keep your own values in local variables (`var score = 10;`). To hand values to another script,
pass them to it: `App.RunScriptAsync("Raid alert", new() { ["score"] = "10" })`.

Common ones:

- **Chat:** `user`, `userLogin`, `userId`, `message`, `messageText` (the message without its Twitch emotes; 7TV, BTTV
  and FFZ emotes are plain text to Twitch, so they stay), `rewardId` (the reward's id when it was sent with a redeem
  that asks for text, empty if not), `fromChannelId` (the channel it was typed in, another one in a shared chat), the
  `is...` badges.
- **A redeem:** `user`, `reward`, `cost`, `input`.
- **Keys and dock buttons:** none.

## What a script can do

Everything goes through these properties. Autocomplete lists every method, and hovering one shows what it does.

| Property | What it's for | e.g. |
| --- | --- | --- |
| `Twitch` | chat, moderation, stream info, polls, predictions, clips, rewards | `await Twitch.SendMessageAsync("hi")` |
| `Obs` | scenes, sources, transforms, volume, filters, recording, text | `await Obs.SetSceneAsync("Gaming")` |
| `Spotify` | play, queue, pause, volume, what's playing | `await Spotify.GetPlaybackAsync()` |
| `Voicemeeter` | mutes, gain, routing, any setting | `Voicemeeter.SetMuted("Stereo Input 1", Switch.Toggle)` |
| `Sound` | sound files and text to speech | `await Sound.SpeakAsync("hello", waitUntilDone: true)` |
| `Data` | variables, tables, cooldowns (the Data tab) | `Data.ChangeVariable("deaths", 1)` |
| `Dashboard` | console docks, indicators, timers, sound docks | `Dashboard.WriteToDock("Notes", "hi")` |
| `Widgets` | wheels, plinko, alerts, clips (queued), image party, mic bounce | `await Widgets.ShowAlertAsync("Alert", new() { Text = "hi" })` |
| `Input` | what's held right now | `Input.IsKeyDown("Shift")` |
| `App` | the console, configs, bindings on/off, other scripts, locks | `App.SetBindingOn("Super TTS", Switch.Off)` |

Some quick notes:

- **`Async` methods** talk to something outside the app (Twitch, OBS, Spotify): `await` them. The rest (Data,
  Dashboard, Voicemeeter, Input) are immediate.
- **On/off/toggle** settings take a `Switch`: `Switch.On`, `Switch.Off`, `Switch.Toggle`.
- **Names are case-insensitive** where the app looks something up by name (docks, tables, variables, configs,
  wheels). OBS names are OBS's own.
- **Data rows** are an id, or `column=value`, like the blocks: `Data.GetValue("points", "user=" + user, "total")`.
  `Data.GetRow` / `GetRows` give `DataRow`s: `row.Id`, `row["column"]`.
- **Twitch reads** give records: `(await Twitch.GetUserAsync("name"))?.DisplayName`,
  `(await Twitch.GetChannelAsync("name")).Category`.
- **Bindings by label:** `App.SetBindingOn(label, Switch.Off)` / `App.IsBindingOn(label)` find a binding by the
  label typed on it (its key, chat row or bind box), in the configs in use on every tab. Give it a label first; no
  binding with that label, or two, is an error. It stays that way after a restart, like its on/off button.
- **Timers:** `Dashboard.GetTimer("Timers", "Super TTS")` is the timer as it is now (`SecondsLeft`, `IsPaused`, ...),
  null when none is running.
- **Voices:** `Sound.VoiceList` has every voice with its `Language`, `Accent` and `Gender`, e.g. the British ones:
  `Sound.VoiceList.Where(v => v.Accent == "UK")`. Speak with a voice's `Name`.
- **Any normal .NET** works too: `Math`, LINQ, `DateTime`, `Random.Shared`, `string.Join`, `HttpClient`, files.

## Waiting

```csharp
await WaitAsync(2.5);                      // seconds
await WaitAsync(TimeSpan.FromMinutes(1));
```

Waits stop by themselves when the run is cancelled (its binding removed, the app closing, its run limit). Don't use
`Thread.Sleep`: it can't be cancelled, and the loop limit counts it as not waiting.

## Seeing what it does

`Print` writes a line in the script's **Output** (the bottom panel, under its limits), not the app console:

```csharp
Print($"cost is {P.cost}");
PrintParameters(); // every parameter this run has, one per line
```

The Output also has the script's compiles and its errors, so it tells the whole story of one script. It keeps this
session's last 200 lines; **Clear** empties it. `App.Log` still writes in the app console, like the App Console
Message block.

## Errors

Anything the app can't do throws a `StreamAssistException` (OBS not connected, no dock with that name, a Twitch
request that failed). Left alone it ends the run, and the console shows
`<binding>: <reason> (line 12)` (the script's Output shows it too). Any other exception is logged the same way.

```csharp
try { await Obs.SetSceneAsync("BRB"); }
catch (StreamAssistException) { await Twitch.SendMessageAsync("OBS isn't running"); }

// your own error: logged under the binding's name, ends the run
var user = await Twitch.GetUserAsync(name) ?? throw new StreamAssistException($"there's no twitch user '{name}'");

Stop(); // ends the run quietly, like the Stop block (or just return)
```

## Limits

Every run is on a background thread, so a stuck script never freezes the app. The bottom panel's three boxes keep it
in check (seconds; empty or `Off` means no limit):

- **Loop limit** (5 s): a loop that goes on this long without waiting for anything is stopped
  (`stopped, looped 5 s without waiting (loop limit) (line 9)`). A loop that awaits something each time round (a
  `WaitAsync`, a Twitch or OBS call) can run forever.
- **Run limit** (off): the most a whole run can take.
- **Lock wait** (10 s): how long it waits for something another run has locked (below).

Recursion that never ends is stopped too. A catch inside the loop can't keep a stopped run going.

To do this, the app quietly adds a check to the top of every loop and method when it compiles. You won't see it,
and line numbers don't change. Code stuck *inside* something .NET does (an endless `Thread.Sleep`, a web request
with no timeout) can't be stopped: it doesn't freeze the app, but that run never ends until you restart it.

## Runs at the same time, and locks

Two triggers close together (two viewers redeeming at once) run **at the same time** on different threads. Usually
that doesn't matter. It does when a run reads something, works it out, and writes it back: the other run can change
it in between, and one change is lost. Lock it for that part:

```csharp
using (await Data.LockTableAsync("points"))
{
    var now = Data.GetValue("points", "user=" + user, "total");
    // ... work it out ...
    Data.SetValue("points", "user=" + user, "total", newTotal);
}
```

- **`Data.LockTableAsync(table)` / `Data.LockVariableAsync(name)`:** while you hold it, every other run (blocks too)
  that reads or changes that table or variable waits until you're done. The app's own tabs don't wait.
- **`App.LockAsync("any name")`:** a lock of your own; only runs asking for the same name wait. For steps that
  mustn't overlap, or a `static` field the runs of one script share.
- **Releasing:** the `using` lets go however the block ends; a lock still held when the run ends is let go then.
  Waiting longer than the binding's Lock wait fails with `waited 10 s for table points, another run has it locked`.
- **One binding's runs start in order:** a key's press and release always run in that order, so you don't need a
  lock for that.

## Shared helpers

Files in `Config/Scripts/Shared/` are compiled into **every** script, so a helper written once can be used anywhere.
`LocalVolume.cs` there is an example (the numpad volume keys use it).

Each script gets its own copy of them, though: a `static` field in a Shared class isn't shared between different
scripts, and every script's statics start over when it's recompiled. To keep a value between scripts or across
restarts, use a variable (`Data`).

A Shared helper can't use a script's `Twitch`, `Data`, … properties directly; pass them in
(`LocalVolume.ChangeAsync(Data, Spotify, Obs, 2)`).

## Callbacks

Some things finish later: a timer, a plinko ball landing, a queued spin starting. Pass what should happen then, and it
runs as part of the same run (its limits, its locks), even after `RunAsync` has returned:

```csharp
Dashboard.StartTimer("Timer", "goose", 10, async () => await Obs.SetSourceVisibleAsync("Goose Party", Switch.Off, "Common"));
```

## Widget queues

Wheels, plinko boards, alerts and clips are queues: each spin, drop, alert or clip waits its turn, and its task finishes
once it has ended. Await it to wait for the result, or don't to carry on. What you set in the request becomes the
widget's settings in its box (null leaves the box's own); `Label` is what its row in the box's queue says.
`SetPaused(widget, true)` holds a queue like its box's pause button: the one running stops where it is (a clip can't,
it plays on) and nothing new starts until it's resumed; its task waits with it.
`await Widgets.RefreshInObsAsync()` reloads every OBS browser source showing a widget: OBS never retries a page that
failed to load, so one opened before the app stays empty until it's reloaded.

```csharp
var spin = await Widgets.SpinWheelAsync("Wheel", new() { Label = "Wheel redeem", Options = ["Pushups", new Choice("Squats", 3)] });
if (spin.Outcome == RunOutcome.Finished) await Twitch.SendMessageAsync($"The wheel says: {spin.Winner}");

await Widgets.ShowAlertAsync("Alert", new() { File = "Videos/follow.mp4", Text = $"{P.user} followed!", StretchToVideo = true });

Widgets.AddImages("Goose Party", "Images/GriddyGoose.gif", 5, seconds: 300);                  // all the same
Widgets.AddImages("Goose Party", "Images/GriddyGoose.gif", 40, () => new(Size: Between(150, 300), Seconds: Between(240, 360))); // each its own
```

## Running other scripts

`await App.RunScriptAsync("Raid alert")` runs a Scripts tab script (blocks or C#) and waits for it, with this run's
parameters plus any you pass. `App.StartScript(...)` starts it and carries on straight away. A script started this
way shares the locks of the run that started it.

## Good to know

- **The Test button** runs it once with the Parameters list's values, the same as a real trigger.
- **"Missing partial modifier"** when compiling means the class lost its `partial` (the app writes the other part).
- **A script that doesn't compile never runs.** An older version isn't used either: running it logs
  `doesn't compile, fix it first`.
- **Copying a binding** (paste, copying a config) gives the copy its own file with the same code.
- **Scripts no binding uses** are moved to `Config/Scripts/Removed/` when the app starts.
- **Scripts have full access to your PC**, like any program. Only run code you wrote or trust.
- **`Print`** is the easiest way to see what's going on: it writes in the script's Output.

## Examples

These are in `Config/Scripts`, converted from their blocks. Each binding still has its blocks too, so you can switch
back.

**`!quote` / `!quote 3`** (`hb1nxdhotwk7.cs`): a parameter that may be empty, a random row, reading a row.

```csharp
var n = P.n.Trim();
var id = n == "" ? Data.RandomRow("quotes") : int.TryParse(n, out var picked) ? picked : 0;

if (Data.GetRow("quotes", id) is not { } quote)
{
    await Twitch.SendMessageAsync("No quote found");
    return;
}

await Twitch.SendMessageAsync($"\"{quote["quote"]}\", {quote["date"]}");
```

**`!costmore`** (`sgflkw4i9n8s.cs`): sorting a table with LINQ, numbers with thousands separators.

```csharp
var top = Data.GetRows("spentOnCostMore")
    .OrderByDescending(row => row["total"] as int? ?? int.MinValue) // empty totals last
    .Take(5)
    .Select(row => $"{row["user"]}: {row["total"]:#,0} points over {row["num"]:#,0} redeems");

await Twitch.SendMessageAsync(string.Join(", ", top));
```

**`!song`** (`y82lwnzjb0os.cs`): a record that may be null, pattern matching.

```csharp
var playback = await Spotify.GetPlaybackAsync();

if (playback is { IsPlaying: true, Song: { } song })
    await Twitch.SendMessageAsync($"Now playing: {song.Title} by {song.Artist}");
else
    await Twitch.SendMessageAsync("Spotify is not currently playing anything");
```

**`!so <user>`** (`d22tw5hd88xb.cs`): Twitch lookups, your own error.

**Make this cost more** (`f9cihhp37je9.cs`): changing a reward, a table lock around read-modify-write.

**Numpad 4 / 5 / .** (`tpucw6jqli7z.cs`, `imcf5zfztrxg.cs`, `x89b8wzm0u8e.cs`): the volume maths moved into
`Shared/LocalVolume.cs`, so each key's script is one line:

```csharp
public override Task RunAsync() => LocalVolume.ChangeAsync(Data, Spotify, Obs, LocalVolume.Step);
```

**Super TTS** (redeem `eeztx4hlc0x1.cs`, chat row `qieum2ypsmwp.cs`, names in `Shared/SuperTts.cs`): a timer that
says whether something is on, a table lock, a `static` shared by the runs of one script, `Print` to see why.

The redeem only starts a timer on the Timers dock (redeeming again adds 3 minutes):

```csharp
Dashboard.StartTimer(SuperTts.TimerDock, SuperTts.Timer, SuperTts.Seconds, ifRunning: TimerIfRunning.AddTime);
```

The chat row is a `//` row next to Hoss's, inside a Try All so both run on every message. It reads while that timer
runs, so pausing the timer makes it last longer, Skip ends it, and nothing can leave it on after a restart:

```csharp
if (Dashboard.GetTimer(SuperTts.TimerDock, SuperTts.Timer) == null) return; // Super TTS isn't on
if (P.fromChannelId != P.channelId) return; // another channel in a shared chat
if (P.rewardId != "") return;               // sent with a redeem
...
if (WhySpam(P.userId, text) is { } why)
{
    Print($"skipped {P.user}: {why} ({text})");
    return;
}

var voice = await VoiceOfAsync(P.userId, P.user); // their voice from the userTTS table, a random one the first time
await Sound.SpeakAsync(ShortenRuns(text), voice, dock: SuperTts.SoundDock);
```

The spam limits are constants at the top of the file (how many repeated words, messages per 10 seconds, ...).
