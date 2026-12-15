using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Data.Model;
using StreamAssist.Core.Utilities;
using StreamAssist.Scripting;
using StreamAssist.Shell;

namespace StreamAssist.Components.CSharp.Api;



// fills in a chat response's {variables} (Commands.FillAsync, Command Table rows), like Nightbot's $(...):
//   {1} {2:} {2:4} {:3} {1|fallback}  the words after the command (from {rest}), a range of them, a fallback when empty
//   {name}                             a run parameter ({user}, {rest}, {count}, ...), else a Data variable
//   {touser} {random} {pick} {eval} {time} {uptime} {game} {title}  the functions below (Functions)
// Variables nest ({eval {1} * 2}, {pick {user}, nobody}); one that's unknown stays as typed. A function is one entry
// in Functions: its name, whether it gets what's typed after it as typed (eval fills its own) and what it gives
public static class CommandVariables
{
    // constants



    private const int MaxDepth = 10; // variables inside variables, deeper is left as typed
    private const int MaxLength = 500; // a chat message's most, so one variable can't make a huge one

    private static readonly Regex Words = new(@"^(?<from>\d+)?(?<range>:(?<to>\d+)?)?(\|(?<fallback>.*))?$", RegexOptions.Singleline);
    private static readonly Regex Range = new(@"^\s*(?<low>-?\d+)\s*-\s*(?<high>-?\d+)\s*$");



    // a function's call: what's typed after its name (its variables filled in, unless it's raw) and the run
    public sealed record Call(string Argument, Run Run);

    // the run a response is filled for: its parameters and its API (e.g. Twitch for {uptime})
    public sealed record Run(IReadOnlyDictionary<string, string> Parameters, ScriptApi Api)
    {
        // the words after the command, e.g. "!hug @bob gently" -> ["@bob", "gently"]
        public IReadOnlyList<string> Words { get; } =
            (Parameters.TryGetValue("rest", out var rest) ? rest : "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    private sealed record Function(bool Raw, Func<Call, Task<string>> Fill);



    private static readonly Dictionary<string, Function> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        // the first word after the command (without an @), or the chatter if there's none
        ["touser"] = new(false, call => Task.FromResult(call.Run.Words.Count > 0 ? call.Run.Words[0].TrimStart('@') : call.Run.Parameters.GetValueOrDefault("user", ""))),

        // a whole number, 1-100 or in a range: {random 1-6}, {random 6} (1-6)
        ["random"] = new(false, call => Task.FromResult(RandomIn(call.Argument).ToString(CultureInfo.InvariantCulture))),

        // one of its items at random, split by commas (or by spaces if there are none): {pick heads, tails}
        ["pick"] = new(false, call => Task.FromResult(Pick(call.Argument))),

        // a formula (the Expression block's): {eval 2 + 2}, {eval {1} * 2}, {eval {count} > 10 ? "wow" : "ok"}
        ["eval"] = new(true, Eval),

        // the time here, or in a time zone: {time}, {time Europe/London}
        ["time"] = new(false, call => Task.FromResult(TimeIn(call.Argument))),

        // how long the stream has been live, "offline" when it isn't
        ["uptime"] = new(false, async call => await call.Run.Api.Twitch.GetLiveStreamAsync() is { } stream ? Duration(stream.Uptime) : "offline"),

        // the stream's category and title
        ["game"] = new(false, async call => (await call.Run.Api.Twitch.GetChannelAsync()).Category),
        ["title"] = new(false, async call => (await call.Run.Api.Twitch.GetChannelAsync()).Title),
    };



    // public api



    // the text with its variables filled in; a function that fails throws (e.g. {eval} with a typo, {uptime} without twitch)
    public static Task<string> FillAsync(string text, Run run) => FillAsync(text, run, 0);



    // helpers



    private static async Task<string> FillAsync(string text, Run run, int depth)
    {
        var result = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] != '{' || CloseOf(text, i) is not { } close)
            {
                result.Append(text[i++]);
                continue;
            }

            var inner = text[(i + 1)..close];
            result.Append(depth >= MaxDepth ? text[i..(close + 1)] : await FillOneAsync(inner, run, depth));
            i = close + 1;
        }
        return result.ToString();
    }



    // one {...}: words, a function, or a parameter / variable by name; unknown: as typed
    private static async Task<string> FillOneAsync(string inner, Run run, int depth)
    {
        var trimmed = inner.Trim();

        var words = Words.Match(trimmed);
        if (words.Success && (words.Groups["from"].Success || words.Groups["range"].Success))
        {
            var picked = WordsOf(run.Words, words);
            return picked != "" || !words.Groups["fallback"].Success ? picked : await FillAsync(words.Groups["fallback"].Value, run, depth + 1);
        }

        var space = trimmed.IndexOfAny([' ', '\t']);
        var name = space < 0 ? trimmed : trimmed[..space];
        var argument = space < 0 ? "" : trimmed[(space + 1)..].Trim();

        if (Functions.TryGetValue(name, out var function))
        {
            var filled = function.Raw ? argument : await FillAsync(argument, run, depth + 1);
            var value = await function.Fill(new Call(filled, run));
            return value.Length > MaxLength ? value[..MaxLength] : value;
        }

        if (argument == "" && ValueOf(name, run) is { } named) return named;
        return "{" + inner + "}";
    }



    // where the } closing the { at start is (nested ones counted), null if it's never closed
    private static int? CloseOf(string text, int start)
    {
        var depth = 0;
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return i;
        }
        return null;
    }



    // {2} is the second word, {2:} the second on, {2:4} the second to the fourth, {:3} the first three
    private static string WordsOf(IReadOnlyList<string> words, Match match)
    {
        var from = match.Groups["from"].Success ? int.Parse(match.Groups["from"].Value, CultureInfo.InvariantCulture) : 1;
        var to = !match.Groups["range"].Success ? from
            : match.Groups["to"].Success ? int.Parse(match.Groups["to"].Value, CultureInfo.InvariantCulture)
            : words.Count;

        if (from < 1) from = 1;
        if (to > words.Count) to = words.Count;
        return from > to ? "" : string.Join(" ", words.Skip(from - 1).Take(to - from + 1));
    }



    // a run parameter (exact name first, then case ignored), then a Data variable; null if neither
    private static string? ValueOf(string name, Run run)
    {
        if (name == "" || name.Any(char.IsWhiteSpace)) return null;
        if (run.Parameters.TryGetValue(name, out var value)) return value;

        var match = run.Parameters.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase));
        if (match.Key != null) return match.Value;

        return UiThread.Run(() => GlobalContext.DataModel?.TryGetVariable(name, out _, out var variable) == true ? ValueTypes.ToText(variable) : null);
    }



    private static int RandomIn(string range)
    {
        if (range.Trim() == "") return Random.Shared.Next(1, 101);

        int low = 1, high;
        var match = Range.Match(range);
        if (match.Success)
        {
            low = int.Parse(match.Groups["low"].Value, CultureInfo.InvariantCulture);
            high = int.Parse(match.Groups["high"].Value, CultureInfo.InvariantCulture);
        }
        else if (!int.TryParse(range.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out high))
            throw new StreamAssistException($"{{random {range}}} isn't a range like 1-6");

        if (low > high) (low, high) = (high, low);
        return Random.Shared.Next(low, high + 1);
    }



    private static string Pick(string items)
    {
        var options = (items.Contains(',') ? items.Split(',') : items.Split((char[]?)null))
            .Select(o => o.Trim()).Where(o => o != "").ToList();
        return options.Count == 0 ? "" : options[Random.Shared.Next(options.Count)];
    }



    // a formula with its {variables} going in as values (never pasted into the formula, so chat can't change it),
    // or as escaped text inside "quotes"
    private static async Task<string> Eval(Call call)
    {
        var raw = call.Argument;
        var values = new Dictionary<string, object>();
        var formula = new StringBuilder();
        var i = 0;
        while (i < raw.Length)
        {
            if (raw[i] != '{' || CloseOf(raw, i) is not { } close)
            {
                formula.Append(raw[i++]);
                continue;
            }

            var value = await FillOneAsync(raw[(i + 1)..close], call.Run, 1);
            if (InQuotes(raw, i)) formula.Append(value.Replace("\\", "\\\\").Replace("\"", "\\\""));
            else
            {
                var name = $"_v{values.Count}";
                values[name] = Formula.ReadValue(value);
                formula.Append(name);
            }
            i = close + 1;
        }

        if (!Formula.TryEvaluate(formula.ToString(), values, null, out var result, out var error))
            throw new StreamAssistException($"{{eval {raw}}} {error}");
        return result == null ? "" : ValueTypes.ToText(result);
    }



    // whether the {variable} starting here is inside "text" (an odd number of unescaped quotes before it)
    private static bool InQuotes(string text, int index)
    {
        var inside = false;
        for (var i = 0; i < index; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == '"') inside = !inside;
        }
        return inside;
    }



    // e.g. "3:45 PM"; a zone by its name (IANA, e.g. Europe/London, or Windows, e.g. GMT Standard Time)
    private static string TimeIn(string zone)
    {
        var now = DateTime.Now;
        if (zone.Trim() != "")
        {
            try
            {
                now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, zone.Trim());
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                throw new StreamAssistException($"{{time {zone}}} isn't a time zone (e.g. Europe/London)");
            }
        }
        return now.ToString("h:mm tt", CultureInfo.InvariantCulture);
    }



    // "2 hours 5 minutes", "5 minutes", "40 seconds"
    private static string Duration(TimeSpan time)
    {
        static string Unit(int n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";

        var hours = (int)time.TotalHours;
        if (hours > 0) return time.Minutes > 0 ? $"{Unit(hours, "hour")} {Unit(time.Minutes, "minute")}" : Unit(hours, "hour");
        return time.Minutes > 0 ? Unit(time.Minutes, "minute") : Unit(Math.Max(0, time.Seconds), "second");
    }
}
