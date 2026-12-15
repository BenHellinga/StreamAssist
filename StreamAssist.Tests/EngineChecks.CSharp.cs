using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.CSharp.Background;
using StreamAssist.Components.OutputConsole.Model;

namespace StreamAssist.Tests;



internal static partial class EngineChecks
{
    // ---- C# scripts: files, compiling, running, errors, copies, sweeping (on the main thread, errors are counted) ----
    private static void CSharpScripts()
    {
        int Errors() { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); return AppLog.Lines.Count(l => l.Contains("] error - ")); }
        string LastError() { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); return AppLog.Lines.Last(l => l.Contains("] error - ")); }
        string LastLine() { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); return AppLog.Lines.Last(); }

        var config = Path.Combine(Path.GetTempPath(), "streamassist-scripts-" + Guid.NewGuid().ToString("N")); // its own Config/: backups go in its Backups/
        var folder = Path.Combine(config, "Scripts");
        var scripts = new ScriptManager(folder, watch: false);
        var before = BindableModel.Scripts;
        BindableModel.Scripts = scripts;
        try
        {
            Check("scripts: the project file VS Code reads is written, pointing at the API",
                File.ReadAllText(Path.Combine(folder, ScriptManager.ProjectFileName)).Contains("StreamAssist.Scripting.dll") && Directory.Exists(scripts.SharedFolder));

            // switching to C# gives it a script, the template compiles
            var binding = new BindableModel();
            binding.SwitchToCSharp();
            var id = binding.ScriptId!;
            Check("scripts: switching to C# picks an id, which counts as content", binding.IsCSharp && binding.HasContent && id.Length == 12 && char.IsLetter(id[0]));
            Check("scripts: the template is written and compiles", scripts.TryCreateScript(id, "Test binding", held: true)
                && File.ReadAllText(scripts.PathOf(id)).Contains("OnReleasedAsync") && scripts.GetCompiledAsync(id).GetAwaiter().GetResult() != null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Check("scripts: its status says it compiled", scripts.GetStatus(id)?.State == ScriptState.Ready);

            void Write(string body)
            {
                File.WriteAllText(scripts.PathOf(id), $$"""
                    // Test binding (written by the app)
                    namespace Scripts.Test;

                    public sealed class Script : StreamAssistScript
                    {
                    {{body}}
                    }
                    """);
                scripts.Compile(id).GetAwaiter().GetResult();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }
            TriggerContext Run(TriggerPhase phase = TriggerPhase.Once, Dictionary<string, string>? parameters = null)
            {
                var context = new TriggerContext(phase, default, parameters ?? new() { ["user"] = "joe" });
                scripts.RunAsync(id, context, ScriptLimits.Default).GetAwaiter().GetResult();
                return context;
            }

            // parameters, the app console, waits, released
            Write("""
                    public override async Task RunAsync()
                    {
                        App.Log("hello " + Parameters["user"] + " " + Parameters.Get("missing", "fallback"));
                        await WaitAsync(0.01);
                    }

                    public override Task OnReleasedAsync()
                    {
                        App.Log("let go");
                        return Task.CompletedTask;
                    }
                """);
            var e0 = Errors();
            Run();
            Check("scripts: reads parameters, App.Log prints a line", LastLine().EndsWith("] hello joe fallback") && Errors() == e0);
            Run(TriggerPhase.Stop);
            Check("scripts: a key's release runs OnReleasedAsync", LastLine().EndsWith("] let go"));

            // errors: logged once with the binding's title and the line; Stop is quiet
            Write("""
                    public override Task RunAsync()
                    {
                        var x = 1;
                        throw new InvalidOperationException("boom");
                    }
                """);
            var e1 = Errors();
            Run();
            Check("scripts: an exception is logged with its title and line", Errors() == e1 + 1 && LastError().EndsWith("error - Test binding: boom (line 9)"));
            Check("scripts: and in its Output, without its title", scripts.Output(id)[^1].EndsWith("] error - boom (line 9)"));
            Write("""
                    public override Task RunAsync() => Task.FromResult(Parameters["nope"]);
                """);
            Run();
            Check("scripts: a missing parameter is an error", LastError().Contains("Test binding: no parameter 'nope'"));
            Write("""
                    public override async Task RunAsync()
                    {
                        try { await Twitch.SendMessageAsync("hi"); }
                        catch (StreamAssistException) { App.Log("caught"); }
                        await Twitch.SendMessageAsync("again");
                    }
                """);
            var eApi = Errors();
            Run();
            var apiErrors = Errors(); // runs the console's queued lines first
            Check("scripts: an API failure can be caught, uncaught it's logged once under the binding's name",
                AppLog.Lines.Any(l => l.EndsWith("] caught")) && apiErrors == eApi + 1 && LastError().Contains("Test binding: chatbot not set up"));
            Write("""
                    public override Task RunAsync()
                    {
                        Stop();
                        App.Log("after stop");
                        return Task.CompletedTask;
                    }
                """);
            var e2 = Errors();
            Run();
            Check("scripts: Stop ends it quietly", Errors() == e2 && !LastLine().EndsWith("after stop"));

            // a script that doesn't compile: logged when compiled and on every run, never runs an older version
            Write("""
                    public override Task RunAsync() { return Task.CompletedTask }
                """);
            Check("scripts: a compile error is logged with its line", LastError().Contains("Test binding: doesn't compile (line 6:") && scripts.GetStatus(id)?.State == ScriptState.Error);
            var e3 = Errors();
            Run();
            Check("scripts: running one that doesn't compile logs it each time", Errors() == e3 + 1 && LastError().Contains("doesn't compile, fix it first"));
            File.WriteAllText(scripts.PathOf(id), "// Test binding (written by the app)\nnamespace Scripts.Test;\npublic sealed class Other { }\n");
            scripts.Compile(id).GetAwaiter().GetResult();
            Check("scripts: a file without a script class doesn't compile", LastError().Contains("no class that extends StreamAssistScript"));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var output = scripts.Output(id);
            Check("scripts: the Output has each compile, every error on its own line",
                output.Any(l => l.EndsWith("] compiled")) && output.Any(l => l.Contains("] error - line 6:")) && output[^1].EndsWith("] error - no class that extends StreamAssistScript"));
            var logChanged = false;
            scripts.OutputChanged += changedId => logChanged |= changedId == id;
            scripts.ClearOutput(id);
            Check("scripts: clearing the Output empties it", scripts.Output(id).Count == 0 && logChanged);

            // parameters are read-only; Print and PrintParameters write in the script's Output (not the console)
            Write("""
                    public override Task RunAsync() { Parameters["user"] = "x"; return Task.CompletedTask; }
                """);
            Check("scripts: parameters can't be set", scripts.GetStatus(id)?.State == ScriptState.Error);
            Write("""
                    public override Task RunAsync()
                    {
                        Print($"cost is {5}");
                        Print("two\nlines");
                        PrintParameters();
                        return Task.CompletedTask;
                    }
                """);
            scripts.ClearOutput(id);
            var consoleLines = AppLog.Lines.Count;
            Run(parameters: new() { ["user"] = "joe", ["cost"] = "5" });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var printed = scripts.Output(id);
            Check("scripts: Print writes in its Output, a line after the first indented", printed.Count == 3 && printed[0].EndsWith("] cost is 5") && printed[1].EndsWith("] two\n           lines"));
            Check("scripts: PrintParameters lists them sorted", printed.Count == 3 && printed[2].EndsWith("] parameters:\n             cost = 5\n             user = joe"));
            Check("scripts: Print doesn't write in the console", AppLog.Lines.Count == consoleLines);

            // through its binding: only the mode picked runs
            Write("""
                    public override Task RunAsync() { App.Log("from c#"); return Task.CompletedTask; }
                """);
            var blocks = new RecordBlock { Tag = "blocks" };
            binding.TryAddBlock(blocks);
            RecordBlock.Log.Clear();
            binding.RunOnceAsync(null, default).GetAwaiter().GetResult();
            Check("scripts: in C# mode the script runs, not the blocks", LastLine().EndsWith("] from c#") && RecordBlock.Log.Count == 0);
            binding.SwitchToBlocks();
            binding.RunOnceAsync(null, default).GetAwaiter().GetResult();
            Check("scripts: switched back, the blocks run and the script is kept", RecordBlock.Log.SequenceEqual(new[] { "blocks" }) && binding.ScriptId == id);
            binding.SwitchToCSharp();

            // saved and loaded; a copy gets its own file
            var json = System.Text.Json.JsonSerializer.Serialize(binding);
            Check("scripts: the mode and script are saved", json.Contains("\"mode\":\"csharp\"") && json.Contains($"\"script\":\"{id}\""));
            var copy = BindableModel.DeepCopy(binding);
            Check("scripts: a copy gets its own script file with the same code", copy.ScriptId is { } copyId && copyId != id && copy.IsCSharp
                && File.ReadAllText(scripts.PathOf(copyId)) == File.ReadAllText(scripts.PathOf(id)));
            var blocksOnly = System.Text.Json.JsonSerializer.Serialize(new BindableModel());
            Check("scripts: a blocks binding saves no mode or script", !blocksOnly.Contains("mode") && !blocksOnly.Contains("script"));

            // a new binding starts as C# with no script: nothing to save until its script is first opened
            var draft = BindableModel.CreateCSharpDraft(withOnPressed: true);
            var draftChanges = 0; draft.Changed += () => draftChanges++;
            Check("new binding: C#, no script, nothing to save yet", draft.IsCSharp && draft.ScriptId == null && draft.Root.Blocks.Count == 1 && draftChanges == 0);
            draft.EnsureScriptId();
            var draftId = draft.ScriptId;
            draft.EnsureScriptId();
            Check("new binding: opening it picks its script once (a change, so a draft saves)", draftId != null && draft.ScriptId == draftId && draftChanges == 1 && draft.HasContent);
            draft.Dispose();

            // the template's namespace follows the copy's id
            var fresh = new BindableModel();
            fresh.SwitchToCSharp();
            scripts.TryCreateScript(fresh.ScriptId!, "Fresh", held: false);
            var freshCopy = BindableModel.DeepCopy(fresh);
            Check("scripts: a copied template is renamed into its own namespace",
                !File.ReadAllText(scripts.PathOf(freshCopy.ScriptId!)).Contains(fresh.ScriptId![1..]) && !File.ReadAllText(scripts.PathOf(fresh.ScriptId!)).Contains("OnReleasedAsync"));

            // typed parameters: P, written from the binding's Parameters list (the script is partial, in its own namespace)
            var ns = $"Scripts.{char.ToUpperInvariant(id[0])}{id[1..]}";
            scripts.WriteParameters(id,
            [
                new("user", ValueKind.Text, "the chatter's <name>"),
                new("cost", ValueKind.Int, "points"),
                new("ratio", ValueKind.Double, "a ratio"),
                new("isVip", ValueKind.Bool, "vip"),
                new("event", ValueKind.Text, "a keyword"),
                new("missing", ValueKind.Text, "never passed"),
            ]);
            var generated = Path.Combine(scripts.GeneratedFolder, id + ".cs");
            Check("scripts: P is written next to the script", File.ReadAllText(generated).Contains("public int cost =>") && File.ReadAllText(generated).Contains("public string @event =>")
                && File.ReadAllText(generated).Contains("&lt;name&gt;"));
            File.WriteAllText(scripts.PathOf(id), $$"""
                // Test binding (written by the app)
                namespace {{ns}};

                public sealed partial class Script : StreamAssistScript
                {
                    public override Task RunAsync()
                    {
                        int doubled = P.cost * 2;
                        App.Log($"P {P.user} {doubled} {P.ratio * 2} {P.isVip} {P.@event} [{P.missing}]");
                        return Task.CompletedTask;
                    }
                }
                """);
            scripts.Compile(id).GetAwaiter().GetResult();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Run(parameters: new() { ["user"] = "joe", ["cost"] = "21", ["ratio"] = "0.25", ["isVip"] = "true", ["event"] = "raid" });
            Check("scripts: P reads each parameter as its kind", LastLine().EndsWith("] P joe 42 0.5 True raid []"));
            var eP = Errors();
            Run(parameters: new() { ["user"] = "joe", ["cost"] = "lots" });
            Check("scripts: a P number that isn't one is an error naming it", Errors() == eP + 1 && LastError().EndsWith("Test binding: parameter 'cost' isn't a whole number ('lots') (line 8)"));
            var stamp = File.GetLastWriteTimeUtc(generated);
            scripts.WriteParameters(id, [new("user", ValueKind.Text, "the chatter's <name>"), new("cost", ValueKind.Int, "points"), new("ratio", ValueKind.Double, "a ratio"),
                new("isVip", ValueKind.Bool, "vip"), new("event", ValueKind.Text, "a keyword"), new("missing", ValueKind.Text, "never passed")]);
            Check("scripts: P isn't rewritten when it's the same", File.GetLastWriteTimeUtc(generated) == stamp);

            // sweeping: files no binding has are backed up and deleted
            File.WriteAllText(scripts.PathOf("orphanscript1"), "// nobody's");
            File.WriteAllText(Path.Combine(scripts.GeneratedFolder, "orphanscript1.cs"), "// nobody's");
            copy.Dispose();
            scripts.SweepUnused(BindableModel.LiveScriptIds);
            var orphanBackups = Directory.Exists(scripts.BackupFolderOf("orphanscript1")) ? Directory.GetFiles(scripts.BackupFolderOf("orphanscript1")) : [];
            Check("scripts: an unused script is backed up and deleted, used ones stay", !File.Exists(scripts.PathOf("orphanscript1"))
                && orphanBackups.Length == 1 && orphanBackups[0].EndsWith("-removed.cs") && File.ReadAllText(orphanBackups[0]) == "// nobody's"
                && File.Exists(scripts.PathOf(id)) && scripts.BackupFolderOf("orphanscript1").StartsWith(Path.Combine(config, "Backups", "Scripts")));
            Check("scripts: an unused script's P goes, a used one's stays", !File.Exists(Path.Combine(scripts.GeneratedFolder, "orphanscript1.cs")) && File.Exists(generated));

            binding.Dispose();
            fresh.Dispose();
            freshCopy.Dispose();
        }
        finally
        {
            BindableModel.Scripts = before;
            scripts.Dispose();
            try { Directory.Delete(config, true); } catch (IOException) { }
        }
    }
}
