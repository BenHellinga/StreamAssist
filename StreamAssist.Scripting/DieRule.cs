using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace StreamAssist.Scripting;



/// <summary>Which of some dice rolled together count: the highest or lowest ones kept, or dropped.</summary>
public enum DicePick { All, KeepHighest, KeepLowest, DropHighest, DropLowest }



/// <summary>
/// A test on a die's number ("5", ">=5", "&lt;3"; Op "max": its highest), its sign and share left aside: half a d6 showing a
/// 6 is a 6, and so is a d-6's -6.
/// </summary>
public readonly record struct DieMatch(string Op, double Number = 0)
{
    public bool Matches(double value, double highest) => Op switch
    {
        "max" => value >= highest - 1e-9,
        ">=" => value >= Number - 1e-9,
        "<=" => value <= Number + 1e-9,
        ">" => value > Number + 1e-9,
        "<" => value < Number - 1e-9,
        _ => Math.Abs(value - Number) < 1e-9,
    };

    public override string ToString() => Op == "max" ? "" : (Op == "=" ? "" : Op) + Number.ToString("0.######", CultureInfo.InvariantCulture);
}



/// <summary>
/// What happens to dice once they've landed, as written after them (in any order, each once): "r1" throws one again for as
/// long as it lands on a 1 ("ro1": once; "r&lt;=2"), "!" throws another when it lands on its highest ("!>=5": on 5 or more),
/// "kh3" / "kl3" keep the 3 highest / lowest, "dh1" / "dl1" drop them (1 when left out), ">=5" counts the dice that are 5
/// or more instead of adding them up. Tests are a number or one after =, >, &lt;, >= or &lt;=, as they say (> isn't "or more").
/// They're done in that order: rerolls, extra dice, keeping, counting.
/// </summary>
public sealed record DieRule(DieMatch? Reroll = null, bool RerollsOnce = false, DieMatch? Explode = null, DicePick Pick = DicePick.All, int PickCount = 1, DieMatch? Success = null)
{
    private const string Test = @"(>=|<=|>|<|=)?(\d+(?:\.\d+)?)";
    private static readonly Regex Piece = new($@"\G(?:(?<reroll>ro?){Test}|(?<explode>!)(?:{Test})?|(?<pick>kh|kl|dh|dl|k)(?<count>\d{{0,3}})|(?<success>(?=[<>=])){Test})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Nothing happens to them: they're added up.</summary>
    public static DieRule None { get; } = new();

    /// <summary>The rule written that way ("" for none); null if it can't be read.</summary>
    public static DieRule? Parse(string text)
    {
        var rule = None;
        for (var at = 0; at < text.Length;)
        {
            var piece = Piece.Match(text, at);
            if (!piece.Success || piece.Length == 0) return null;
            at += piece.Length;

            // the plain groups are the test's: each of the three ways to write one has its own two
            DieMatch? test = null;
            for (var g = 1; g <= 6; g += 2)
                if (piece.Groups[g + 1].Success)
                    test = new(piece.Groups[g].Success ? piece.Groups[g].Value : "=", double.Parse(piece.Groups[g + 1].Value, CultureInfo.InvariantCulture));

            if (piece.Groups["reroll"].Success && rule.Reroll == null) rule = rule with { Reroll = test, RerollsOnce = piece.Groups["reroll"].Length == 2 };
            else if (piece.Groups["explode"].Success && rule.Explode == null) rule = rule with { Explode = test ?? new("max") };
            else if (piece.Groups["success"].Success && rule.Success == null) rule = rule with { Success = test };
            else if (piece.Groups["pick"].Success && rule.Pick == DicePick.All)
            {
                var pick = piece.Groups["pick"].Value.ToLowerInvariant() switch { "kl" => DicePick.KeepLowest, "dh" => DicePick.DropHighest, "dl" => DicePick.DropLowest, _ => DicePick.KeepHighest };
                rule = rule with { Pick = pick, PickCount = piece.Groups["count"].Length == 0 ? 1 : int.Parse(piece.Groups["count"].Value, CultureInfo.InvariantCulture) };
            }
            else return null; // the same thing twice
        }
        return rule;
    }

    /// <summary>What's wrong with that rule on a die with that many sides ("" if nothing).</summary>
    public static string Problem(string text, double sides, bool isComplex) =>
        Parse(text) is not { } rule ? $"'{text}' isn't something dice do, like kh3, ! or r1"
        : rule == None ? ""
        : isComplex ? "complex dice have no highest or lowest"
        : rule.Explode != null && Math.Abs(sides) is 0 or 1 ? "a d0 or d1 can't explode, it always rolls its highest"
        : "";

    /// <summary>As it's written ("r1>=5!kh3").</summary>
    public override string ToString() =>
        (Reroll is { } reroll ? (RerollsOnce ? "ro" : "r") + reroll : "")
        + (Success is { } success ? (success.Op == "=" ? "=" : "") + success : "")
        + (Explode is { } explode ? "!" + explode : "")
        + Pick switch { DicePick.KeepHighest => "kh", DicePick.KeepLowest => "kl", DicePick.DropHighest => "dh", DicePick.DropLowest => "dl", _ => "" }
        + (Pick == DicePick.All ? "" : PickCount.ToString(CultureInfo.InvariantCulture));
}
