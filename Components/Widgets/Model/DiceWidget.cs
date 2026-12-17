using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using StreamAssist.Core.Utilities;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Scripting;

namespace StreamAssist.Components.Widgets.Model;



// one die as it's saved: its sides (a negative one, e.g. -6, takes away), its decimal places (a decimal die, e.g. 5.5
// with 1, rolls 1 to 5.5 in tenths on a d6), its imaginary part's (not 0: a complex die, Sides its real part), how much
// of a die it is (Portion: 1 whole, 0.5 half, negative taken away and thrown backward, 0 none: Die's) and its own
// colours (empty: the widget's)
public sealed class DieData
{
    [JsonPropertyName("sides")] public double Sides { get; set; } = 6;
    [JsonPropertyName("places")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Places { get; set; }
    [JsonPropertyName("imaginary")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Imaginary { get; set; }
    [JsonPropertyName("imaginaryPlaces")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ImaginaryPlaces { get; set; }

    [JsonIgnore] public double Portion { get; set; } = 1;
    [JsonInclude] [JsonPropertyName("portion")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private double? JsonPortion { get => Portion == 1 ? null : Portion; set => Portion = value ?? 1; }

    [JsonIgnore] public bool IsComplex => Imaginary != 0;
    [JsonIgnore] public bool IsThrown => Portion != 0 && !IsNumber; // a 0d one isn't

    // advantage and disadvantage: the same dice twice in a row, Set 0 then 1, only the highest or lowest total counting
    [JsonPropertyName("keep")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public DiceKeep Keep { get; set; }
    [JsonPropertyName("set")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Set { get; set; }

    // what it does once it's landed (DieRule: "kh3", "!"; dice in a row with the same one are kept or dropped together,
    // IsFirst starting another such set), and whether it's not a die but a number added to the total (its Sides)
    [JsonPropertyName("rule")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Rule { get; set; } = "";
    [JsonPropertyName("first")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool IsFirst { get; set; }
    [JsonPropertyName("number")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool IsNumber { get; set; }

    public DieData Copy() => (DieData)MemberwiseClone();
    public bool IsSameDie(DieData other) => (Sides, Places, Imaginary, ImaginaryPlaces, Portion, Rule, IsFirst, IsNumber)
        == (other.Sides, other.Places, other.Imaginary, other.ImaginaryPlaces, other.Portion, other.Rule, other.IsFirst, other.IsNumber);

    public static DieData From(Die d) => new() { Sides = d.Sides, Places = d.Places, Imaginary = d.Imaginary, ImaginaryPlaces = d.ImaginaryPlaces, Portion = d.Portion,
        Keep = d.Keep, Set = d.Set, Rule = d.Rule ?? "", IsFirst = d.IsFirst, IsNumber = d.IsNumber, Color = d.Color ?? "", NumberColor = d.NumberColor ?? "" };

    // where each set of dice kept or dropped together starts and ends: a run of dice with the same such Rule, ended by one
    // that IsFirst or another advantage set
    public static IEnumerable<(int Start, int End, DieRule Rule)> Picks(IReadOnlyList<DieData> dice)
    {
        for (var i = 0; i < dice.Count;)
        {
            var end = i + 1;
            if (dice[i].Rule == "" || DieRule.Parse(dice[i].Rule) is not { Pick: not DicePick.All } rule) { i = end; continue; }
            while (end < dice.Count && !dice[end].IsFirst && DieRule.Parse(dice[end].Rule) == rule && (dice[end].Keep, dice[end].Set) == (dice[i].Keep, dice[i].Set)) end++;
            yield return (i, end, rule);
            i = end;
        }
    }

    // where each advantage or disadvantage starts in a list of dice and where its second set does, and its end: a run of
    // dice with the same Keep, ended by going back to Set 0
    public static IEnumerable<(int Start, int Second, int End)> Choices(IReadOnlyList<DieData> dice)
    {
        for (var i = 0; i < dice.Count; i++)
        {
            if (dice[i].Keep == DiceKeep.All) continue;
            var (start, second) = (i, i);
            while (second < dice.Count && (dice[second].Keep, dice[second].Set) == (dice[start].Keep, 0)) second++;
            var end = second;
            while (end < dice.Count && (dice[end].Keep, dice[end].Set) == (dice[start].Keep, 1)) end++;
            yield return (start, second, end);
            i = Math.Max(end, start + 1) - 1;
        }
    }

    [JsonPropertyName("color")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Color { get; set; } = "";
    [JsonPropertyName("numberColor")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string NumberColor { get; set; } = "";
}



// what a roll changes on its widget before it's queued (null: as it is): these become the box's settings
public sealed record DiceChanges(
    IReadOnlyList<DieData>? Dice = null, double? RollSeconds = null, double? ShowSeconds = null, double? DieSize = null,
    string? Color = null, string? NumberColor = null, int? BoardWidth = null, int? BoardHeight = null, bool? ShowTotal = null,
    string? HitSound = null, string? LandSound = null, double? HitVolume = null, double? LandVolume = null, string? OutputDevice = null);



// what a die's faces say: its sides as asked for (Sides: 5.5, -6) and decimal places (Places: 1 for 5.5 or 20.0), its
// number (Result, picked fairly), the face the physics landed it on (Shown) and which numbers trade places so it says
// Result (Labels: a face's number -> the number it shows; any not in it show their own). A decimal result between two
// numbers (3.2) has the face it landed on say 3 and the one it leans towards say 4; its faces say whole numbers (a d5.5
// is a d6). A complex die's (Complex) are its two polygons' instead: Sides, Places and Result are its real part's
public sealed record DieFaces(double Sides, int Places, double Result, int Shown, IReadOnlyDictionary<int, int> Labels, ComplexFaces? Complex = null)
{
    public int ShapeSides => DiceNumbers.ShapeOf(Sides);
    public bool IsNegative => Complex == null && Sides < 0;
    public bool IsDecimal => Places > 0;
    public bool IsPartStrip => Complex == null && Math.Abs(Sides) is > 0 and < 1; // a d0.75: as much of a strip as it rolled, nothing written on it
    public double Imaginary => Complex?.Imaginary.Result ?? 0;

    // its number big once it's landed (a decimal one's to its places, e.g. 3.20; a negative one's with its sign; a
    // complex one's both parts, 3 + 2.5i)
    public string BigText => Complex != null ? Complex.Text
        : IsDecimal || IsNegative ? DiceNumbers.Format(Result, Places) : DiceNumbers.Text((int)Result, ShapeSides);

    public int LabelOf(int label) => Labels.TryGetValue(label, out var shown) ? shown : label;

    public string TextOf(int label) => (IsNegative ? "-" : "") + DiceNumbers.Text(LabelOf(label), ShapeSides); // a negative die's faces say their sign



    // faces as a resting die shows them: its highest number on top
    public static DieFaces Resting(double sides, int places) => new(sides, places, DiceNumbers.ShapeOf(sides), DiceNumbers.ShapeOf(sides), new Dictionary<int, int>());
}



// one die's roll, decided when its roll's turn comes: what its faces say (Faces), whether the face it landed on is
// underneath (ShowBig: a d4's, so its number is drawn big on it once it lands), its colours, and where it is every
// DiceMotion.SampleSeconds: x, y on the board, how high it's bounced (0 to 1) and its turn (a quaternion: w, x, y, z;
// a complex die's: its real polygon's turn, its imaginary one's, how far through its tumble it is, 0). How much of a die
// it is (Portion; a part one is drawn cut by Cut, a complex one across the screen at CutAngle) and so what it counts (Result: its number times that); a taken-away
// one's path runs backward (it starts where it lands)
public sealed record DieRoll(DieShape Shape, DieFaces Faces, bool ShowBig, string Color, string NumberColor, float[] Path, double Portion = 1, DieCut? Cut = null, double CutAngle = 0)
{
    // when it's thrown and when it's landed, in the roll's seconds (its path is only between them)
    public double Start { get; init; }
    public double End { get; init; }

    // when it's fallen out of the count (rerolled, not kept, the worse of two): it fades from then. Null: it counts
    public double? DroppedAt { get; init; }
    public bool Dropped => DroppedAt != null;

    // what it adds to the total: its number, or 1 for one that's counted instead (5d10>=8)
    public double? Counted { get; init; }
    public double Worth => Counted ?? Result;

    public const int Stride = 7;

    public double Result => Math.Round(Faces.Result * Portion, Die.MaxPlaces);
    public double Imaginary => Math.Round(Faces.Imaginary * Portion, Die.MaxPlaces);
    public bool IsReversed => Portion < 0;
    public int Shown => Faces.Shown;
    public int LabelOf(int label) => Faces.LabelOf(label);

    // its number big on it: what it counts (a part one's share)
    public string BigText => Portion == 1 ? Faces.BigText : Faces.Complex != null ? DiceNumbers.Complex(Result, Imaginary) : DiceNumbers.Format(Result);

    // whether its number is drawn big once it's landed: a decimal one's too (it's balancing between two numbers), a
    // complex one's (its numbers are small, and on two faces), a part strip's (it has none on it), and a part one's (it
    // counts other than its number). Never a taken-away one's: it would pop up before the throw
    public bool IsBig => !IsReversed && (Faces.Complex != null || DiceNumbers.IsBig(ShowBig, Shape.Sides) || (Faces.IsDecimal && !Shape.LandsAnyway)
        || Faces.IsPartStrip || Portion != 1);
}



// where a part die is cut (in its own space, so it turns with it): the part kept is where a point's Dot with Normal is
// at least Offset. Cut any way, before it's thrown (the physics throws what's left: DieBody), placed so that what's left is
// its share of the die's volume
public sealed record DieCut(V3 Normal, double Offset)
{
    private const double SmallestNumber = 0.03; // room for a number on what's left of a face, in die radii: less, and it has none



    // a random cut, any way through it as likely (a d1's strip: across its ring); null for a whole die
    public static DieCut? Random(DieShape shape, double portion, Random random)
    {
        var (z, angle) = (shape.IsMesh ? 0 : random.NextDouble() * 2 - 1, random.NextDouble() * Math.Tau);
        var ring = Math.Sqrt(1 - z * z);
        return For(shape, new V3(ring * Math.Cos(angle), ring * Math.Sin(angle), z), portion);
    }



    // cut square to normal, the part that way kept. Null for a whole die, and for a d0 (it's only its 0: counts 0 either way)
    public static DieCut? For(DieShape shape, V3 normal, double portion)
    {
        if (Math.Abs(portion) is 0 or >= 1 || shape.Glyph != null) return null;
        var along = shape.Vertices.Select(v => v.Dot(normal)).ToList();
        var (lo, hi) = (along.Min(), along.Max());
        if (shape.IsMesh) return new DieCut(normal, hi - Math.Abs(portion) * (hi - lo)); // a twisted strip: its share of its width

        var wanted = Math.Abs(portion) * new DieCut(normal, lo - 1).Volume(shape);
        for (var i = 0; i < 24; i++) // halving in on it
        {
            var middle = (lo + hi) / 2;
            if (new DieCut(normal, middle).Volume(shape) > wanted) lo = middle;
            else hi = middle;
        }
        return new DieCut(normal, (lo + hi) / 2);
    }



    // a face with its number in the middle of what's left of it (its area's), as big as fits
    private static DieFace Moved(DieFace face, List<V3> points)
    {
        var (area, sum) = (0.0, new V3(0, 0, 0));
        for (var i = 1; i + 1 < points.Count; i++)
        {
            var piece = (points[i] - points[0]).Cross(points[i + 1] - points[0]).Length;
            area += piece;
            sum += (points[0] + points[i] + points[i + 1]) * (piece / 3);
        }
        if (area < 1e-9) return face with { Size = 0 };
        var center = sum * (1 / area);
        var size = double.MaxValue;
        for (var i = 0; i < points.Count; i++)
        {
            var edge = points[(i + 1) % points.Count] - points[i];
            if (edge.Length > 1e-6) size = Math.Min(size, (center - points[i]).Cross(edge).Length / edge.Length);
        }
        return face with { Center = center, Size = Math.Min(size, face.Size) };
    }



    // how much of a convex die is kept, and the middle of its weight
    public double Volume(DieShape shape) => Weigh(shape).Volume;
    public V3 CentreOf(DieShape shape) => Weigh(shape).Centre;



    // adds up the cones from a point on the cut to each kept face (the cut's own is flat: nothing)
    private (double Volume, V3 Centre) Weigh(DieShape shape)
    {
        var from = Normal * Offset;
        var volume = 0.0;
        var moment = new V3(0, 0, 0);
        foreach (var (_, points, _) in Apply(shape).Faces)
            for (var i = 1; i < points.Length - 1; i++)
            {
                var cone = (points[0] - from).Dot((points[i] - from).Cross(points[i + 1] - from)) / 6;
                volume += cone;
                moment += (from + points[0] + points[i] + points[i + 1]) * (cone / 4);
            }
        return (volume, volume > 1e-12 ? moment * (1 / volume) : from);
    }



    // each face's part on the kept side (its own corners and where its edges cross the cut; none: cut away), its number
    // moved to the middle of what's left of it and as big as fits there (a strip's stays put), whether that still fits, the cut itself (a convex die's: the crossings in order round the cut, its
    // outside facing -Normal; none for one that isn't convex) and the kept part's middle (where its number goes big)
    public (List<(DieFace Face, V3[] Points, bool KeepsNumber)> Faces, V3[] Cap, V3 Middle) Apply(DieShape shape)
    {
        double Side(V3 v) => v.Dot(Normal) - Offset;
        var faces = new List<(DieFace, V3[], bool)>();
        var crossings = new List<V3>();
        foreach (var face in shape.Faces)
        {
            var points = face.Corners.Select(c => shape.Vertices[c]).ToArray();
            var kept = new List<V3>();
            for (var i = 0; i < points.Length; i++)
            {
                var (a, b) = (points[i], points[(i + 1) % points.Length]);
                var (da, db) = (Side(a), Side(b));
                if (da >= 0) kept.Add(a);
                if (da >= 0 == db >= 0) continue;
                var crossing = a + (b - a) * (da / (da - db));
                kept.Add(crossing);
                crossings.Add(crossing);
            }
            if (kept.Count < 3) continue;
            var whole = points.All(p => Side(p) >= 0);
            var left = whole || shape.IsMesh || face.Label == 0 ? face : Moved(face, kept);
            faces.Add((left, kept.ToArray(), shape.IsMesh ? Side(face.Center) >= face.Size * 0.5 : whole || left.Size > SmallestNumber));
        }

        var all = faces.SelectMany(f => f.Item2).ToList();
        var middle = all.Count > 0 ? all.Aggregate(new V3(0, 0, 0), (sum, v) => sum + v) * (1.0 / all.Count) : new V3(0, 0, 0);
        if (shape.IsMesh || crossings.Count < 3) return (faces, [], middle);

        // the cut's corners round its middle, in the cut's plane
        var centre = crossings.Aggregate(new V3(0, 0, 0), (sum, v) => sum + v) * (1.0 / crossings.Count);
        var u = (Math.Abs(Normal.X) < 0.9 ? new V3(1, 0, 0) : new V3(0, 1, 0)).Cross(Normal).Normalized;
        var w = Normal.Cross(u);
        var cap = crossings.OrderBy(v => Math.Atan2((v - centre).Dot(w), (v - centre).Dot(u))).ToArray();
        return (faces, cap, middle);
    }
}



// a roll's motion: every die's, over Seconds, and when they hit something (the table, an edge, each other: the hit sounds)
public sealed class DiceMotion
{
    public const double SampleSeconds = 1.0 / 40;
    private const double ExtraShare = 0.6; // how long a round of extra dice rolls, of the roll's own time


    public IReadOnlyList<DieRoll> Dice { get; }
    public double Seconds { get; }
    public IReadOnlyList<TimeSpan> Hits { get; }
    public double Total => Math.Round(Dice.Where(d => !d.Dropped).Sum(d => d.Worth) + _number, Die.MaxPlaces); // without what's dropped
    public double ImaginaryTotal => Math.Round(Dice.Sum(d => d.Imaginary), Die.MaxPlaces); // complex dice are never dropped
    public bool IsComplex => Dice.Any(d => d.Faces.Complex != null);
    public string TotalText => IsComplex ? DiceNumbers.Complex(Total, ImaginaryTotal) : DiceNumbers.Format(Total); // "12", "12 + 7i"
    public bool WantsTotal => _addsNumber || Dice.Count != 1 || Dice[0].Portion != 1 || Dice[0].Counted != null; // one whole die says its own number; none says 0



    // a die isn't there before it's thrown; a taken-away one fades in over its first moments, as it starts where it lands;
    // one that's dropped fades most of the way out from then (the page does the same sums)
    public const double DroppedAlpha = 0.25;
    public double AlphaAt(int die, double seconds)
    {
        var d = Dice[die];
        var fade = Math.Min(0.4, (d.End - d.Start) * 0.15);
        if (seconds < d.Start) return 0;
        return (d.IsReversed ? Math.Clamp((seconds - d.Start) / fade, 0, 1) : 1)
            * (d.DroppedAt is { } at ? 1 - (1 - DroppedAlpha) * Math.Clamp((seconds - at) / fade, 0, 1) : 1);
    }



    private readonly double _number; // the plain numbers (d20+5's 5)
    private readonly bool _addsNumber;



    public DiceMotion(IReadOnlyList<DieRoll> dice, double seconds, IReadOnlyList<TimeSpan> hits, double? number = null)
    {
        _number = number ?? 0;
        _addsNumber = number != null;
        Dice = dice;
        Seconds = seconds;
        Hits = hits;
    }



    // where a die is that far in (between its two samples either side)
    public (double X, double Y, double H) PositionAt(int die, double seconds)
    {
        var (path, i, f) = At(die, seconds);
        double Lerp(int k) => path[i * DieRoll.Stride + k] + (path[(i + 1) * DieRoll.Stride + k] - path[i * DieRoll.Stride + k]) * f;
        return (Lerp(0), Lerp(1), Lerp(2));
    }



    // how a die is turned that far in
    public Mat3 OrientationAt(int die, double seconds)
    {
        var (path, i, f) = At(die, seconds);
        Quat Turn(int s) => new(path[s * DieRoll.Stride + 3], path[s * DieRoll.Stride + 4], path[s * DieRoll.Stride + 5], path[s * DieRoll.Stride + 6]);
        return Quat.Lerp(Turn(i), Turn(i + 1), f).ToMat3();
    }



    // how a complex die is turned that far in
    public Tumble TumbleAt(int die, double seconds)
    {
        var (path, i, f) = At(die, seconds);
        double Lerp(int k) => path[i * DieRoll.Stride + k] + (path[(i + 1) * DieRoll.Stride + k] - path[i * DieRoll.Stride + k]) * f;
        var faces = Dice[die].Faces.Complex!;
        var own = Dice[die].IsReversed ? Dice[die].End - seconds : seconds - Dice[die].Start; // a taken-away one's own time runs backward
        return new Tumble(Lerp(3), Lerp(4), Lerp(5), own >= faces.Real.SettleSeconds, own >= faces.Imaginary.SettleSeconds);
    }



    // the dice thrown onto a width x height board (pixels), each size wide, as real dice (DicePhysics), that roll sped
    // up or slowed down to last seconds; then each one's number picked fairly (every face as likely; a decimal die's
    // anywhere from 1 to its sides in steps of its places: 20.5 in tenths, 20.05 in hundredths) and swapped with the one
    // it physically landed on. places: each die's decimal places (none: whole dice). imaginary: each die's imaginary
    // part (its sides and places; sides 0: not a complex die), a complex die's two polygons rolled on their own (Complex).
    // portions: how much of a die each is (none: whole ones): 0d ones aren't thrown; taken-away ones are thrown on their
    // own (passing through the rest) and their paths and hits run backward. No dice thrown: nothing moves, nothing hits. controls:
    // what else each die is for (advantage, its Rule, a plain number; none: they're just added up). Rerolls and exploding
    // dice are thrown in once the rest have landed, hitting those where they lie, so the roll gets longer (Seconds)
    public static DiceMotion Simulate(IReadOnlyList<(double Sides, string Color, string NumberColor)> dice, double seconds, double width, double height, double size, Random random,
        IReadOnlyList<int>? places = null, IReadOnlyList<(double Sides, int Places)>? imaginary = null, IReadOnlyList<double>? portions = null,
        IReadOnlyList<DieData>? controls = null)
    {
        double PortionOf(int d) => controls?[d].IsNumber == true ? 0 : portions?[d] ?? 1;
        var rules = Enumerable.Range(0, dice.Count).Select(d => DieRule.Parse(controls?[d].Rule ?? "") ?? DieRule.None).ToList();
        var rolls = new SortedDictionary<(int Die, int Round), DieRoll>(); // a die's extra ones right after it
        var hits = new List<TimeSpan>();
        var lying = new List<LyingDie>();

        // the dice, then round after round of the ones thrown for those that are rerolled or explode
        var wave = Enumerable.Range(0, dice.Count).Where(d => PortionOf(d) != 0).ToList();
        var rerolled = new HashSet<int>(); // the ones of this round that are a reroll
        var (start, length) = (0.0, seconds);
        for (var round = 0; wave.Count > 0; round++)
        {
            var landing = new List<(int Die, LyingDie Lying)>();
            foreach (var backward in new[] { false, true })
            {
                var group = wave.Where(d => PortionOf(d) < 0 == backward).ToList();
                if (group.Count == 0) continue;
                var (thrown, groupHits, still) = Throw(group, length, width, height, size, random, dice, places, imaginary, PortionOf, lying);
                foreach (var (d, roll) in thrown)
                {
                    if (backward) Reverse(roll.Path);
                    rolls[(d, round)] = roll with { Start = start, End = start + length };
                }
                hits.AddRange(groupHits.Select(t => TimeSpan.FromSeconds(start) + (backward ? TimeSpan.FromSeconds(length) - t : t)));
                if (!backward) landing.AddRange(still);
            }

            var next = new List<int>();
            var again = new HashSet<int>();
            if (round < Die.MaxExtraThrows)
                foreach (var d in wave)
                {
                    if (rolls.Count + next.Count >= Die.MaxDice) break;
                    var (roll, rule, highest) = (rolls[(d, round)], rules[d], Math.Abs(dice[d].Sides));
                    var number = Math.Abs(roll.Faces.Result);
                    if (rule.Reroll?.Matches(number, highest) == true && !(rule.RerollsOnce && rerolled.Contains(d)))
                    {
                        rolls[(d, round)] = roll with { DroppedAt = start + length };
                        again.Add(d);
                        next.Add(d);
                    }
                    else if (rule.Explode?.Matches(number, highest) == true) next.Add(d);
                }
            lying.AddRange(landing.Where(l => !again.Contains(l.Die)).Select(l => l.Lying)); // a rerolled one's only a ghost now
            (wave, rerolled) = (next, again);
            start += length;
            length = Math.Max(0.5, seconds * ExtraShare);
        }
        var end = Math.Max(start, seconds);

        // what counts, now they've all landed: the kept ones of each set, the ones that pass, the better of two sets
        void Drop(IEnumerable<(int, int)> keys)
        {
            foreach (var key in keys.ToList()) rolls[key] = rolls[key] with { DroppedAt = end };
        }
        List<(int Die, int Round)> Counting(int from, int to) => rolls.Where(r => r.Key.Die >= from && r.Key.Die < to && !r.Value.Dropped).Select(r => r.Key).ToList();
        double NumbersIn(int from, int to) => controls == null ? 0 : Enumerable.Range(from, to - from).Where(d => controls[d].IsNumber).Sum(d => controls[d].Sides);

        foreach (var (from, to, rule) in DieData.Picks(controls ?? []))
        {
            // by what each is worth, taken away or not (-4d6kh3 takes away the best three)
            var best = Counting(from, to).OrderByDescending(k => rolls[k].Faces.Result * Math.Abs(rolls[k].Portion)).ToList();
            Drop(rule.Pick switch
            {
                DicePick.KeepHighest => best.Skip(rule.PickCount),
                DicePick.KeepLowest => best.SkipLast(rule.PickCount),
                DicePick.DropHighest => best.Take(rule.PickCount),
                _ => best.TakeLast(rule.PickCount),
            });
        }
        foreach (var key in Counting(0, dice.Count))
        {
            if (rules[key.Die].Success is not { } success) continue;
            if (success.Matches(Math.Abs(rolls[key].Faces.Result), Math.Abs(dice[key.Die].Sides))) rolls[key] = rolls[key] with { Counted = Math.Sign(rolls[key].Portion) };
            else Drop([key]);
        }
        var plain = NumbersIn(0, dice.Count);
        foreach (var (first, second, last) in DieData.Choices(controls ?? []))
        {
            double TotalOf(int from, int to) => Math.Round(Counting(from, to).Sum(k => rolls[k].Worth) + NumbersIn(from, to), Die.MaxPlaces);
            var (one, other) = (TotalOf(first, second), TotalOf(second, last));
            var keepsFirst = controls![first].Keep == DiceKeep.Highest ? one >= other : one <= other;
            var (from, to) = keepsFirst ? (second, last) : (first, second);
            plain -= NumbersIn(from, to);
            Drop(Counting(from, to));
        }
        return new DiceMotion([.. rolls.Values], end, [.. hits.Order()], controls?.Any(c => c.IsNumber) == true ? plain : null);
    }



    // one group of dice thrown together (they bump into each other): each one's roll by its index, the hits, and
    // the ones others can hit once they lie there (not a d0 or a complex die)
    private static (List<(int Die, DieRoll Roll)> Rolls, List<TimeSpan> Hits, List<(int Die, LyingDie Lying)> Lying) Throw(IReadOnlyList<int> group, double seconds, double width, double height, double size, Random random,
        IReadOnlyList<(double Sides, string Color, string NumberColor)> dice, IReadOnlyList<int>? places, IReadOnlyList<(double Sides, int Places)>? imaginary, Func<int, double> portionOf, IReadOnlyList<LyingDie> lying)
    {
        var unit = size / 2; // pixels in a die radius
        bool IsComplex(int d) => imaginary != null && imaginary[d].Sides != 0;

        // its number first: one between two faces is thrown to balance between them, and a part die as what's left of it
        // (one with that many sides its faces aren't numbered is only drawn tipped: Lean)
        // (a die between d0 and d1 is as much of a strip as it rolled, and a part one is cut from that)
        var numbers = group.Select(d => IsComplex(d) ? 0 : Pick(dice[d].Sides, places?[d] ?? 0, random)).ToList();
        var shapes = group.Select((d, g) => ShapeFor(dice[d].Sides, numbers[g])).ToList();
        var cuts = group.Select((d, g) => IsComplex(d) ? null : DieCut.Random(shapes[g], portionOf(d), random)).ToList();
        var bodies = group.Select((d, g) =>
        {
            var shape = shapes[g];
            if (IsComplex(d) || shape.LandsAnyway) return null;
            if (cuts[g] is { } cut) return DieBody.Part(shape, cut, portionOf(d));
            var between = Between(shape, numbers[g]).Share;
            return between > 0 && shape.Sides <= DiceNumbers.NumberedUpTo ? DieBody.Balancing(shape, between) : null;
        }).ToList();

        var (simulated, simSeconds, simHits) = DicePhysics.Simulate(shapes, width / unit, height / unit, random,
            [.. group.Select(d => !IsComplex(d) && dice[d].Sides < 0)], [.. group.Select(IsComplex)], bodies, lying);
        var speed = simSeconds / seconds; // physics seconds a second

        var samples = (int)Math.Ceiling(seconds / SampleSeconds) + 1;
        var rolls = new List<(int, DieRoll)>();
        for (var g = 0; g < simulated.Length; g++)
        {
            var (die, d) = (simulated[g], group[g]);
            var path = new float[samples * DieRoll.Stride];
            var corners = die.Body is { Cut: not null } part ? [.. part.Points.Select(v => v + part.Centre)] : die.Shape.Vertices;
            var previous = new Quat(1, 0, 0, 0);
            for (var s = 0; s < samples; s++)
            {
                var at = Math.Min(s * SampleSeconds, seconds) * speed / DicePhysics.SampleSeconds;
                var i = Math.Min((int)at, die.Positions.Length - 2);
                var f = Math.Clamp(at - i, 0, 1);
                if (i < 0) (i, f) = (0, 0); // a single physics sample
                var j = Math.Min(i + 1, die.Positions.Length - 1);
                var p = die.Positions[i] + (die.Positions[j] - die.Positions[i]) * f;
                var q = Quat.Lerp(die.Turns[i], die.Turns[j], f);
                if (q.Dot(previous) < 0) q = q.Negated; // the same turn either way: kept on the near side, so drawing between samples is smooth
                previous = q;

                // how high it's bounced: its lowest corner above the table, 4 radii up being as high as it's drawn (a
                // complex die is a ball to the physics)
                var turn = q.ToMat3();
                var lowest = IsComplex(d) ? p.Z - DicePhysics.ComplexRadius : corners.Min(v => turn.Apply(v).Z) + p.Z;
                float[] values = [(float)(p.X * unit), (float)(p.Y * unit), (float)Math.Clamp(lowest / 4, 0, 1), (float)q.W, (float)q.X, (float)q.Y, (float)q.Z];
                values.CopyTo(path, s * DieRoll.Stride);
            }

            var (sides, digits, portion) = (dice[d].Sides, places?[d] ?? 0, portionOf(d));
            if (IsComplex(d))
            {
                var complex = Complex(sides, digits, imaginary![d], seconds, samples, random, path);
                rolls.Add((d, new DieRoll(die.Shape, complex, true, dice[d].Color, dice[d].NumberColor, path, portion,
                    CutAngle: Math.Abs(portion) < 1 ? random.NextDouble() * Math.Tau : 0)));
                continue;
            }
            var faces = Faces(die, sides, digits, numbers[g], random, path, samples);
            rolls.Add((d, new DieRoll(die.Shape, faces, !die.Top, dice[d].Color, dice[d].NumberColor, path, portion, cuts[g])));
        }

        var still = group.Select((d, g) => (d, new LyingDie(simulated[g].Shape, simulated[g].Body, simulated[g].Positions[^1], simulated[g].Turns[^1], dice[d].Sides < 0)))
            .Where(l => !IsComplex(l.d) && l.Item2.Shape.Glyph == null).ToList();
        return (rolls, [.. simHits.Select(t => TimeSpan.FromSeconds(Math.Min(t / speed, seconds)))], still);
    }



    // a path played backward: its samples in the other order (a taken-away die's: it starts where it landed)
    private static void Reverse(float[] path)
    {
        var count = path.Length / DieRoll.Stride;
        var sample = new float[DieRoll.Stride];
        for (var (a, b) = (0, count - 1); a < b; a++, b--)
        {
            Array.Copy(path, a * DieRoll.Stride, sample, 0, DieRoll.Stride);
            Array.Copy(path, b * DieRoll.Stride, path, a * DieRoll.Stride, DieRoll.Stride);
            Array.Copy(sample, 0, path, b * DieRoll.Stride, DieRoll.Stride);
        }
    }



    // a number from 1 to sides (either way, its sign left off), every one places apart as likely (a d0's is always 0;
    // one between d0 and d1 from 0 to its sides: a d0.75 from 0 to 0.75)
    private static double Pick(double sides, int places, Random random)
    {
        var top = Math.Abs(sides);
        var step = Math.Pow(10, -places);
        if (top == 0) return 0;
        if (top < 1) return Math.Round(random.Next((int)Math.Round(top / step) + 1) * step, places);
        return Math.Round(1 + random.Next((int)Math.Round((top - 1) / step) + 1) * step, places);
    }



    // a die's shape: its number of sides' (a d5.5's is a d6), or, between d0 and d1, as much of the d1's strip as its
    // number (a sliver for 0)
    public static DieShape ShapeFor(double sides, double number) =>
        Math.Abs(sides) is > 0 and < 1 ? DieShape.Strip(Math.Abs(number)) : DieShape.For(DiceNumbers.ShapeOf(sides));



    // a complex die's faces: each part's flat die rolled along its own line (Polygon.Roll) and slowed or sped up to
    // settle at its own moment in the roll (at 70 to 95% of it), its number picked fairly and its edges relabelled so the
    // one it landed on says it (tipped towards the next for a decimal one), the whole 4D shape tumbling until both have
    // settled. Written into its path: each sample's real and imaginary turn and how far through its tumble it is
    private static DieFaces Complex(double sides, int places, (double Sides, int Places) imaginary, double seconds, int samples, Random random, float[] path)
    {
        (DicePart Part, double[] Turns) Roll(double partSides, int partPlaces)
        {
            var shape = PolygonShape.For(DiceNumbers.ShapeOf(partSides));
            var (turns, landed) = Polygon.Roll(shape, random);
            var settle = seconds * (0.7 + random.NextDouble() * 0.25);
            var number = Pick(partSides, partPlaces, random);
            return (Polygon.Part(shape, partSides, partPlaces, partSides < 0 ? -number : number, landed, settle), turns);
        }

        var (real, realTurns) = Roll(sides, places);
        var (other, otherTurns) = Roll(imaginary.Sides, imaginary.Places);
        var tumbles = Enumerable.Range(0, 4).Select(_ => random.Next(-2, 3) is var n && n != 0 ? n : 1).ToList();
        var faces = new ComplexFaces(real, other, tumbles, 0.5 + (random.NextDouble() - 0.5) * 0.8, (random.NextDouble() - 0.5) * 8);

        static double TurnAt(DicePart part, double[] turns, double t)
        {
            var at = Math.Min(t, part.SettleSeconds) / part.SettleSeconds * (turns.Length - 1);
            var i = Math.Min((int)at, turns.Length - 2);
            return turns[i] + (turns[i + 1] - turns[i]) * (at - i) + part.Lean;
        }

        for (var s = 0; s < samples; s++)
        {
            var t = Math.Min(s * SampleSeconds, seconds);
            float[] values = [(float)TurnAt(real, realTurns, t), (float)TurnAt(other, otherTurns, t), (float)Duoprism.Ease(t / faces.TumbleSeconds), 0];
            values.CopyTo(path, s * DieRoll.Stride + 3);
        }
        return new DieFaces(sides, places, real.Result, 0, new Dictionary<int, int>(), faces);
    }



    // the whole number below one, and how far past it it is (0.2 of the way from 3 to 4; 0: on a face)
    private static (int Low, double Share) Between(DieShape shape, double number)
    {
        var low = (int)Math.Floor(number + 1e-9);
        var share = low < shape.Sides ? number - low : 0;
        return (low, share < 1e-9 ? 0 : Math.Round(share, Die.MaxPlaces));
    }



    // what a die's faces say so it lands on number (its sides' sign added): the face it landed on trades numbers with it.
    // A number between two (3.2) has it balancing on the edge between them: the face it landed on says the lower (3), the
    // one it's tipped towards the higher (4). A cut one's number isn't picked but seen: its faces as they're numbered, each
    // counting as much as it shows from above (DieBody.Seen), to a tenth; fair, as it's cut and thrown any way round
    private static DieFaces Faces(SimulatedDie die, double sides, int places, double number, Random random, float[] path, int samples)
    {
        var labels = new Dictionary<int, int>();
        var result = sides < 0 ? -number : number;
        if (die.Shape.LandsAnyway) return new DieFaces(sides, places, result, die.Face.Label, labels); // a d0's 0, a d1's strip: no numbers to move

        if (die.Body?.Cut is { } cut)
        {
            var seen = DieBody.Seen(die.Shape, cut, die.Turns[^1].ToMat3());
            var sum = Math.Round(seen.Sum(f => f.Weight * Math.Min(f.Face.Label, Math.Abs(sides))), 1); // a d5.5's 6 is worth 5.5
            return new DieFaces(sides, places, sides < 0 ? -sum : sum, die.Face.Label, labels);
        }

        int Get(int label) => labels.TryGetValue(label, out var shown) ? shown : label;
        void Trade(int a, int b) => (labels[a], labels[b]) = (Get(b), Get(a));
        int Saying(int shown) => labels.FirstOrDefault(p => p.Value == shown) is { Key: > 0 } found ? found.Key : shown;

        var (low, share) = Between(die.Shape, number);
        var high = low + 1;

        if (share == 0) // on a face: the one it landed on says it
        {
            Trade(die.Face.Label, low);
            return new DieFaces(sides, places, result, die.Face.Label, labels);
        }

        if (die.Toward is { } tipped)
        {
            Trade(die.Face.Label, low);
            Trade(tipped.Label, Saying(high));
            return new DieFaces(sides, places, result, die.Face.Label, labels);
        }

        // a many-sided one, thrown as usual: the numbered face nearest the one it landed on (any of the nearest; a coin's other side: it stands on its rim)
        var others = die.Shape.Faces.Where(f => f.Label > 0 && f.Label != die.Face.Label).ToList();
        var nearest = others.Max(f => f.Normal.Dot(die.Face.Normal));
        var toward = others.Where(f => f.Normal.Dot(die.Face.Normal) > nearest - 1e-6).ElementAt(random.Next(others.Count(f => f.Normal.Dot(die.Face.Normal) > nearest - 1e-6)));

        Trade(die.Face.Label, low);
        Trade(toward.Label, Saying(high));
        Lean(path, samples, die.Face, toward, share);
        return new DieFaces(sides, places, result, die.Face.Label, labels);
    }



    // tips a die from the face it lands on towards another (share of the way: 0.2 is a fifth of the way over) for its
    // whole roll (only a die with more sides than are numbered: it's hardly a tilt): drawn turned by that much the whole time (the physics is as it was), so it bounces about as usual and
    // comes to rest balanced on its edge
    private static void Lean(float[] path, int samples, DieFace face, DieFace toward, double share)
    {
        Quat TurnAt(int s) => new(path[s * DieRoll.Stride + 3], path[s * DieRoll.Stride + 4], path[s * DieRoll.Stride + 5], path[s * DieRoll.Stride + 6]);
        var end = TurnAt(samples - 1).ToMat3();
        var (from, to) = (end.Apply(face.Normal), end.Apply(toward.Normal));
        var axis = to.Cross(from); // turning about this brings toward round to where face was
        var angle = Math.Acos(Math.Clamp(from.Dot(to), -1, 1)) * share;
        axis = axis.Length > 1e-6 ? axis.Normalized : end.Apply(face.Right); // opposite faces (a coin): over its rim, any way

        // the lean as a turn of the die itself (so it tumbles with it, as if the die were made that way), chosen so it
        // ends up just as tipped as it should be: end * tilt = lean * end
        var lean = Quat.Rotation(axis, angle);
        var tilt = Inverse(TurnAt(samples - 1)) * lean * TurnAt(samples - 1);
        for (var s = 0; s < samples; s++)
        {
            var q = TurnAt(s) * tilt;
            float[] values = [(float)q.W, (float)q.X, (float)q.Y, (float)q.Z];
            values.CopyTo(path, s * DieRoll.Stride + 3);
        }
    }



    private static Quat Inverse(Quat q) => new(q.W, -q.X, -q.Y, -q.Z);



    // a die's path and the two samples either side of that far in (i, i + 1) and how far between them (f)
    private (float[] Path, int I, double F) At(int die, double seconds)
    {
        var path = Dice[die].Path;
        seconds -= Dice[die].Start;
        var count = path.Length / DieRoll.Stride;
        if (count < 2) return (path, 0, 0); // never: a roll is at least 0.5 s, so 21 samples
        var at = Math.Clamp(seconds / SampleSeconds, 0, count - 1);
        var i = Math.Min((int)at, count - 2);
        return (path, i, at - i);
    }
}



// one queued roll: the widget's settings as they were when it was queued. Its Motion (the numbers, every die's path) is
// made when its turn comes; it rolls for RollSeconds, lands (Landed: the numbers and total show for ShowSeconds), then
// it's done
public sealed class DiceRun(string label, DiceChanges settings) : WidgetRun(label)
{
    public IReadOnlyList<DieData> Dice { get; } = settings.Dice ?? [];
    public double RollSeconds { get; } = settings.RollSeconds ?? 3;
    public double ShowSeconds { get; } = settings.ShowSeconds ?? 4;
    public double DieSize { get; } = settings.DieSize ?? 120;
    public string Color { get; } = settings.Color ?? DiceWidget.DefaultColor;
    public string NumberColor { get; } = settings.NumberColor ?? "#FFFFFF";
    public int BoardWidth { get; } = settings.BoardWidth ?? 1280;
    public int BoardHeight { get; } = settings.BoardHeight ?? 720;
    public bool ShowTotal { get; } = settings.ShowTotal ?? true;
    public (string Path, double Volume) Hit { get; } = (settings.HitSound ?? "", settings.HitVolume ?? 0.4);
    public (string Path, double Volume) Land { get; } = (settings.LandSound ?? "", settings.LandVolume ?? 0.5);
    public string OutputDevice { get; } = settings.OutputDevice ?? "Default";
    public DiceMotion? Motion { get; private set; } // null until it's worked out (or if that failed: then it's skipped)
    public bool Landed { get; internal set; }
    public IReadOnlyList<double> Rolls => Landed && Motion != null ? Motion.Dice.Select(d => d.Result).ToList() : [];
    public double Total => Landed && Motion != null ? Motion.Total : 0;
    public IReadOnlyList<double> ImaginaryRolls => Landed && Motion is { IsComplex: true } ? Motion.Dice.Select(d => d.Imaginary).ToList() : []; // empty with no complex dice
    public double ImaginaryTotal => Landed && Motion != null ? Motion.ImaginaryTotal : 0;



    // what a script gets for it, ended that way: each die's number (already rounded to its places) and the totals
    // (rounded only to take away adding's own error, e.g. 0.1 + 0.2), empty and 0 unless it finished
    public DiceResult ResultFor(RunOutcome outcome) => outcome == RunOutcome.Finished
        ? new(outcome, Rolls, Total) { ImaginaryRolls = ImaginaryRolls, ImaginaryTotal = ImaginaryTotal, Dropped = Motion!.Dice.Any(d => d.Dropped) ? Motion.Dice.Select(d => d.Dropped).ToList() : [] }
        : new(outcome, [], 0);



    // works out its motion (the physics: up to a couple of seconds for a hundred many-sided dice) in the background, so
    // the app never waits for it; its turn waits for it instead (Ready). In place while runs don't go in the background
    // (the tests)
    internal void PrepareMotion(string widget)
    {
        var dice = Dice.Select(d => (d.Sides, d.Color, d.NumberColor)).ToList();
        var places = Dice.Select(d => d.Places).ToList();
        var imaginary = Dice.Select(d => (d.Imaginary, d.ImaginaryPlaces)).ToList();
        var portions = Dice.Select(d => d.Portion).ToList();
        void Work()
        {
            try
            {
                Motion = DiceMotion.Simulate(dice, RollSeconds, BoardWidth, BoardHeight, DieSize, Random.Shared, places, imaginary, portions, Dice);
            }
            catch (Exception ex)
            {
                UiThread.Post(() => AppLog.WriteError($"can't roll dice '{widget}', physics failed ({ex.Message})"));
            }
        }

        if (UiThread.RunsInBackground) Ready = Task.Run(Work);
        else Work();
    }
}



// a die as it's drawn right now (the preview; the page works out the same from the run it's sent): what its faces say
// (the preview's resting dice show their highest); ShowBig: its number (BigText) is drawn big on it while Settled (it
// landed on a face underneath, its faces are small, it's balancing between two, or it counts other than its number). A
// negative die's colours come inverted. A complex die is drawn from Tumble (Turn and Shape aren't used). A part die is
// drawn cut (Cut; a complex one keeps Share of its drawn width, cut across at CutAngle), a taken-away one faded in (Alpha)
public sealed record DiePose(DieShape Shape, DieFaces Faces, bool ShowBig, string Color, string NumberColor, double X, double Y, double H, Mat3 Turn, Tumble? Tumble = null,
    string BigText = "", bool Settled = false, DieCut? Cut = null, double Alpha = 1, double Share = 1, double CutAngle = 0)
{
    public double Result => Faces.Result;
    public int LabelOf(int label) => Faces.LabelOf(label);
}



// the dice as they're drawn right now: the board, each die's size, the dice (lowest first, so higher ones are drawn
// over them), whether they've landed, the total to show (null for none; "12 + 7i" with complex dice) and how faded in
// they are
public sealed record DiceFrame(int BoardWidth, int BoardHeight, double DieSize, IReadOnlyList<DiePose> Dice, bool Landed, string? Total, double Alpha);



// dice thrown onto the board (a rectangle: the OBS source) from one of its edges, tumbling and bouncing off its edges
// and each other like real dice (DicePhysics), coming to a stop showing their numbers (and their total, with more than
// one), for its Show Time, then gone. Rolls are queued (its box's Add to Queue, a script), each with the dice and
// settings it was queued with (a script's changes become the widget's own). Each die's number is picked fairly when its
// roll's turn comes; its path is worked out then too, so the page and preview only draw it. Its settings are saved; its
// queue only while the app runs. The WidgetManager times the running roll (hit sounds, Land and the land sound, then
// Finish)
public sealed class DiceWidget : QueueWidget
{
    // constants



    public const string DefaultColor = "#C62828";
    public const double MaxSeconds = 60;



    // private



    private List<DieData> _dice;
    private double _rollSeconds;
    private double _showSeconds;
    private double _dieSize;
    private string _color;
    private string _numberColor;
    private int _boardWidth;
    private int _boardHeight;
    private bool _showTotal;
    private string _hitSound;
    private string _landSound;
    private double _hitVolume;
    private double _landVolume;
    private string _outputDevice;
    private DiceResult _lastResult;



    // public



    [JsonIgnore] public override WidgetKind Kind => WidgetKind.Dice;
    [JsonIgnore] protected override (double Width, double Height, bool FillsCanvas) NewBox => (960, 540, false);
    [JsonIgnore] public IReadOnlyList<DieData> Dice => _dice;
    [JsonIgnore] public string DiceText => Notation(_dice); // e.g. "2d6 1d20"
    [JsonIgnore] public double RollSeconds => _rollSeconds;
    [JsonIgnore] public double ShowSeconds => _showSeconds;
    [JsonIgnore] public double DieSize => _dieSize;
    [JsonIgnore] public string Color => _color;
    [JsonIgnore] public string NumberColor => _numberColor;
    [JsonIgnore] public int BoardWidth => _boardWidth;
    [JsonIgnore] public int BoardHeight => _boardHeight;
    [JsonIgnore] public bool ShowTotal => _showTotal;
    [JsonIgnore] public string HitSound => _hitSound; // inside Assets/, empty: the built-in tick
    [JsonIgnore] public string LandSound => _landSound; // empty: the built-in chime
    [JsonIgnore] public double HitVolume => _hitVolume;
    [JsonIgnore] public double LandVolume => _landVolume;
    [JsonIgnore] public string OutputDevice => _outputDevice;
    [JsonIgnore] public DiceRun? Rolling => Current as DiceRun; // rolling or showing its numbers
    [JsonIgnore] public DiceResult LastResult => _lastResult; // the last roll that landed, this session



    // json (values out of range load as the defaults)



    [JsonInclude] [JsonPropertyName("dice")]
    private List<DieData> JsonDice
    {
        get => _dice;
        set => _dice = value != null && DiceProblem(value) == "" ? value : DefaultDice();
    }

    [JsonInclude] [JsonPropertyName("rollSeconds")]
    private double JsonRollSeconds { get => _rollSeconds; set => _rollSeconds = value is >= 0.5 and <= 30 ? value : 3; }

    [JsonInclude] [JsonPropertyName("showSeconds")]
    private double JsonShowSeconds { get => _showSeconds; set => _showSeconds = value is >= 0 and <= MaxSeconds ? value : 4; }

    [JsonInclude] [JsonPropertyName("dieSize")]
    private double JsonDieSize { get => _dieSize; set => _dieSize = value is >= 10 and <= 1000 ? value : 120; }

    [JsonInclude] [JsonPropertyName("color")]
    private string JsonColor { get => _color; set => _color = WidgetOptionList.ParseColor(value ?? "") ?? DefaultColor; }

    [JsonInclude] [JsonPropertyName("numberColor")]
    private string JsonNumberColor { get => _numberColor; set => _numberColor = WidgetOptionList.ParseColor(value ?? "") ?? "#FFFFFF"; }

    [JsonInclude] [JsonPropertyName("boardWidth")]
    private int JsonBoardWidth { get => _boardWidth; set => _boardWidth = value is >= 100 and <= 4000 ? value : 1280; }

    [JsonInclude] [JsonPropertyName("boardHeight")]
    private int JsonBoardHeight { get => _boardHeight; set => _boardHeight = value is >= 100 and <= 4000 ? value : 720; }

    [JsonInclude] [JsonPropertyName("showTotal")]
    private bool JsonShowTotal { get => _showTotal; set => _showTotal = value; }

    [JsonInclude] [JsonPropertyName("hitSound")]
    private string JsonHitSound { get => _hitSound; set => _hitSound = value ?? ""; }

    [JsonInclude] [JsonPropertyName("landSound")]
    private string JsonLandSound { get => _landSound; set => _landSound = value ?? ""; }

    [JsonInclude] [JsonPropertyName("hitVolume")]
    private double JsonHitVolume { get => _hitVolume; set => _hitVolume = Math.Clamp(value, 0, 1); }

    [JsonInclude] [JsonPropertyName("landVolume")]
    private double JsonLandVolume { get => _landVolume; set => _landVolume = Math.Clamp(value, 0, 1); }

    [JsonInclude] [JsonPropertyName("outputDevice")]
    private string JsonOutputDevice { get => _outputDevice; set => _outputDevice = value ?? "Default"; }



    // events



    public event Action? RollLanded; // a roll stopped, its numbers show



    // constructor



    public DiceWidget()
    {
        _dice = DefaultDice();
        _rollSeconds = 3;
        _showSeconds = 4;
        _dieSize = 120;
        _color = DefaultColor;
        _numberColor = "#FFFFFF";
        _boardWidth = 1280;
        _boardHeight = 720;
        _showTotal = true;
        _hitSound = "";
        _landSound = "";
        _hitVolume = 0.4;
        _landVolume = 0.5;
        _outputDevice = "Default";
        _lastResult = new DiceResult(RunOutcome.Finished, [], 0);
    }



    // public api: settings (each logs why it's refused; a script's roll checks them all first with Check)



    public bool TryApply(DiceChanges changes)
    {
        if (Check(changes) is { Length: > 0 } error)
        {
            AppLog.WriteError($"can't set dice '{Name}', {error}");
            return false;
        }

        Apply(changes);
        return true;
    }



    // the box's Dice box: notation like "2d6 1d20" (the same text again keeps the dice's own colours)
    public bool TrySetDiceText(string text)
    {
        if (text.Trim() == DiceText) return true;

        try
        {
            return TryApply(new DiceChanges(Dice: Die.Parse(text).Select(DieData.From).ToList()));
        }
        catch (StreamAssistException ex)
        {
            AppLog.WriteError($"can't set dice '{Name}', {ex.Message}");
            return false;
        }
    }



    // what's wrong with a roll's settings ("" if nothing)
    public static string Check(DiceChanges changes)
    {
        if (changes.Dice is { } dice)
        {
            if (DiceProblem(dice) is { Length: > 0 } bad) return bad;
            if (dice.FirstOrDefault(d => !IsColorOrEmpty(d.Color) || !IsColorOrEmpty(d.NumberColor)) is { } colored)
                return $"'{(IsColorOrEmpty(colored.Color) ? colored.NumberColor : colored.Color)}' isn't a colour like #FFFFFF";
        }
        if (changes.RollSeconds is { } roll && !(roll >= 0.5 && roll <= 30)) return $"roll time {Format(roll)} isn't 0.5 to 30 seconds";
        if (changes.ShowSeconds is { } show && !(show >= 0 && show <= MaxSeconds)) return $"show time {Format(show)} isn't 0 to {MaxSeconds} seconds";
        if (changes.DieSize is { } size && !(size >= 10 && size <= 1000)) return $"die size {Format(size)} isn't 10 to 1000";
        if (changes.Color is { } color && WidgetOptionList.ParseColor(color) == null) return $"'{color}' isn't a colour like #FFFFFF";
        if (changes.NumberColor is { } numberColor && WidgetOptionList.ParseColor(numberColor) == null) return $"'{numberColor}' isn't a colour like #FFFFFF";
        if (changes.BoardWidth is { } width && width is < 100 or > 4000) return $"board width {width} isn't 100 to 4000";
        if (changes.BoardHeight is { } height && height is < 100 or > 4000) return $"board height {height} isn't 100 to 4000";
        if (changes.HitVolume is { } hit && !(hit is >= 0 and <= 1)) return $"hit volume {Format(hit)} isn't 0 to 1";
        if (changes.LandVolume is { } land && !(land is >= 0 and <= 1)) return $"land volume {Format(land)} isn't 0 to 1";
        return "";
    }



    // what's wrong with a list of dice ("" if nothing): none at all, too many thrown (a part one counts, a 0d one
    // doesn't), a bad die, or a portion that isn't -1 to 1 (a complex die's whole or none)
    public static string DiceProblem(IReadOnlyList<DieData> dice)
    {
        if (dice.All(d => d.IsNumber)) return "no dice given";
        if (dice.FirstOrDefault(d => d.IsNumber && !(Math.Abs(d.Sides) <= Die.MaxNumber)) is { } big) return $"{Format(big.Sides)} is more than {Format(Die.MaxNumber)}";
        if (dice.Count(d => d.IsThrown) > Die.MaxDice) return $"more than {Die.MaxDice} dice";
        if (dice.Count(d => d.IsComplex && d.IsThrown) > Die.MaxComplexDice) return $"more than {Die.MaxComplexDice} complex dice";
        if (dice.Where(d => !d.IsNumber).Select(d => Die.Problem(d.Sides, d.Places, d.Imaginary, d.ImaginaryPlaces)).FirstOrDefault(p => p != "") is { } bad) return bad;
        if (dice.FirstOrDefault(d => !(d.Portion >= -1 && d.Portion <= 1)) is { } over) return $"a die's portion {Format(over.Portion)} isn't -1 to 1";
        if (dice.Where(d => !d.IsNumber).Select(d => DieRule.Problem(d.Rule, d.Sides, d.IsComplex)).FirstOrDefault(p => p != "") is { } rule) return rule;
        if (dice.Any(d => d.IsComplex && d.Keep != DiceKeep.All)) return "complex dice have no highest or lowest";
        foreach (var (start, second, end) in DieData.Choices(dice))
            if (second == start || end - second != second - start || Enumerable.Range(start, second - start).Any(i => !dice[i].IsSameDie(dice[i + second - start])))
                return "advantage and disadvantage need the same dice twice, set 0 then set 1";
        return "";
    }



    // public api: rolling



    // queues a roll, its changes (checked first, all or nothing) made the widget's own. Null with an error for a bad
    // change; null and no error (quietly nothing) while it's off
    public DiceRun? TryQueueRoll(DiceChanges? changes, string label, out string error, Action? whenStarts = null, Action<RunOutcome>? whenEnds = null)
    {
        error = "";
        if (IsDisabled) return null;

        if (changes != null)
        {
            error = Check(changes);
            if (error != "") return null;
            Apply(changes);
        }

        var run = new DiceRun(label, Settings()) { WhenStarts = whenStarts, WhenEnds = whenEnds };
        run.PrepareMotion(Name);
        return TryQueue(run) ? run : null;
    }



    // the widget's settings as a roll takes them (its own copy of the dice)
    public DiceChanges Settings() => new(_dice.Select(d => d.Copy()).ToList(),
        _rollSeconds, _showSeconds, _dieSize, _color, _numberColor, _boardWidth, _boardHeight, _showTotal, _hitSound, _landSound, _hitVolume, _landVolume, _outputDevice);



    // the running roll has stopped (the WidgetManager, once its time is up): its numbers show until the WidgetManager
    // finishes it after its Show Time
    public void Land(DiceRun run)
    {
        if (run != Current || run.Landed || run.Motion == null) return;

        run.Landed = true;
        _lastResult = run.ResultFor(RunOutcome.Finished);
        RollLanded?.Invoke();
        RaiseDrawChanged();
    }



    // the dice as they're drawn now: the running roll where it is (rolling, or landed and fading out at the end of its
    // Show Time), otherwise the box's dice lying in a row showing their highest number (the preview's resting look)
    public DiceFrame Frame()
    {
        if (Rolling is { Motion: { } motion } run)
        {
            var t = run.Elapsed.TotalSeconds;
            var poses = motion.Dice.Select((d, i) =>
            {
                var (x, y, h) = motion.PositionAt(i, t);
                var complex = d.Faces.Complex != null;
                return new DiePose(d.Shape, d.Faces, d.IsBig, ColorFor(d.Faces, d.Color, run.Color), ColorFor(d.Faces, d.NumberColor, run.NumberColor),
                    x, y, h, complex ? Mat3.Identity : motion.OrientationAt(i, t), complex ? motion.TumbleAt(i, t) : null,
                    d.BigText, run.Landed || t >= d.End, d.Cut, motion.AlphaAt(i, t), Math.Abs(d.Portion), d.CutAngle);
            }).OrderBy(p => p.H).ToList();
            var landed = run.Landed; // the WidgetManager lands it when its time is up
            var end = motion.Seconds + run.ShowSeconds;
            var alpha = landed ? Math.Clamp((end - t) / 0.4, 0, 1) : 1;
            var total = landed && run.ShowTotal && motion.WantsTotal ? motion.TotalText : null;
            return new DiceFrame(run.BoardWidth, run.BoardHeight, run.DieSize, poses, landed, total, alpha);
        }

        // resting: in rows across the middle of the board (0d ones aren't there; part ones are cut, taken-away ones faint)
        var thrown = _dice.Where(d => d.IsThrown).ToList();
        var count = thrown.Count;
        var perRow = Math.Max(1, (int)Math.Floor(_boardWidth / (_dieSize * 1.15)));
        var rows = (count + perRow - 1) / perRow;
        var resting = thrown.Select((d, i) =>
        {
            var shape = DiceMotion.ShapeFor(d.Sides, d.Sides); // a d0.75 as much of a strip as it can be
            var faces = DieFaces.Resting(d.Sides, d.Places);
            var alpha = d.Portion < 0 ? 0.5 : 1;
            var (row, col) = (i / perRow, i % perRow);
            var inRow = Math.Min(perRow, count - row * perRow);
            var x = _boardWidth / 2.0 + (col - (inRow - 1) / 2.0) * _dieSize * 1.15;
            var y = _boardHeight / 2.0 + (row - (rows - 1) / 2.0) * _dieSize * 1.15;
            if (d.IsComplex) // both polygons on their highest numbers
            {
                var complex = ComplexFaces.Resting(d.Sides, d.Places, d.Imaginary, d.ImaginaryPlaces);
                var whole = faces with { Result = complex.Real.Result, Complex = complex };
                var tumble = new Tumble(Polygon.RestingTurn(complex.Real), Polygon.RestingTurn(complex.Imaginary), 1, false, false);
                return new DiePose(shape, whole, false, ColorFor(whole, d.Color, _color), ColorFor(whole, d.NumberColor, _numberColor), x, y, 0, Mat3.Identity, tumble, Alpha: alpha, Share: Math.Abs(d.Portion));
            }
            var cut = shape.IsMesh || shape.Glyph != null ? null : DieCut.For(shape, shape.FaceOf(shape.Sides).Right.Normalized, d.Portion);
            return new DiePose(shape, faces, false, ColorFor(faces, d.Color, _color), ColorFor(faces, d.NumberColor, _numberColor), x, y, 0, RestingTurn(shape), Cut: cut, Alpha: alpha);
        }).ToList();
        return new DiceFrame(_boardWidth, _boardHeight, _dieSize, resting, false, null, 1);
    }



    // a resting die shows its highest face; a d0's 0 faces the viewer; a d1's strip is tipped back so its twist shows
    private static Mat3 RestingTurn(DieShape shape)
    {
        if (shape.Glyph != null) return Mat3.Identity;
        if (!shape.IsMesh) return DieShape.Resting(shape.FaceOf(shape.Sides), 0);
        var (c, s) = (Math.Cos(0.9), Math.Sin(0.9));
        return new Mat3(1, 0, 0, 0, c, -s, 0, s, c);
    }



    // helpers



    // dice as notation, consecutive ones with the same sides (and taken away or not) together, their portions added up
    // ("2d6 1d20", "1.5d6", "-2d6", "0d10"); a group ends after a part die (as notation puts it), advantage and disadvantage as
    // "adv(1d20)", and what's then there several times in a row as one group ("5(0.5d6 0.5d10)")
    public static string Notation(IReadOnlyList<DieData> dice) => string.Join(" ", Grouped(Terms(dice)));



    private static List<string> Terms(IReadOnlyList<DieData> dice)
    {
        var choices = DieData.Choices(dice).ToDictionary(c => c.Start);
        var picks = DieData.Picks(dice).ToDictionary(p => p.Start);
        List<DieData> Plain(int from, int to, Action<DieData> change) => dice.Skip(from).Take(to - from).Select(d =>
        {
            var die = d.Copy();
            change(die);
            return die;
        }).ToList();

        var parts = new List<string>();
        for (var i = 0; i < dice.Count;)
        {
            var d = dice[i];
            if (choices.TryGetValue(i, out var choice))
            {
                parts.Add($"{(d.Keep == DiceKeep.Highest ? "adv" : "dis")}({Notation(Plain(i, choice.Second, x => x.Keep = DiceKeep.All))})");
                i = choice.End;
                continue;
            }
            if (picks.TryGetValue(i, out var pick)) // "4d6kh3", "(1d8 1d10)kh1"
            {
                var inside = Terms(Plain(i, pick.End, x => (x.Rule, x.IsFirst) = ("", false)));
                parts.Add((inside.Count == 1 ? inside[0] : $"({string.Join(" ", inside)})") + pick.Rule);
                i = pick.End;
                continue;
            }
            if (d.IsNumber)
            {
                parts.Add((d.Sides < 0 ? "" : "+") + DiceNumbers.Format(d.Sides));
                i++;
                continue;
            }

            var j = i;
            while (j < dice.Count && !dice[j].IsNumber && dice[j].Keep == DiceKeep.All && dice[j].Rule == d.Rule && dice[j].Sides == d.Sides && dice[j].Places == d.Places
                && dice[j].Imaginary == d.Imaginary && dice[j].ImaginaryPlaces == d.ImaginaryPlaces && Math.Sign(dice[j].Portion) == Math.Sign(d.Portion))
                if (Math.Abs(dice[j++].Portion) is > 0 and < 1) break;
            var count = DiceNumbers.Format(dice.Skip(i).Take(j - i).Sum(x => x.Portion));
            var sides = DiceNumbers.Format(d.Sides, d.Places);
            parts.Add((d.IsComplex
                ? $"{count}d({sides}{(d.Imaginary < 0 ? "-" : "+")}{DiceNumbers.Format(Math.Abs(d.Imaginary), d.ImaginaryPlaces)}i)"
                : $"{count}d{sides}") + DieRule.Parse(d.Rule));
            i = Math.Max(j, i + 1);
        }
        return parts;
    }



    // parts with each run that's there several times in a row as one group: the longest stretch that covers, its shortest run
    private static List<string> Grouped(List<string> parts)
    {
        var grouped = new List<string>();
        for (var i = 0; i < parts.Count;)
        {
            var (length, times) = (1, 1);
            for (var run = 1; i + run * 2 <= parts.Count; run++)
            {
                var count = 1;
                while (i + run * (count + 1) <= parts.Count && Enumerable.Range(0, run).All(k => parts[i + k] == parts[i + run * count + k])) count++;
                if (count > 1 && run * count > length * times) (length, times) = (run, count);
            }
            grouped.Add(times == 1 ? parts[i] : $"{times}({string.Join(" ", Grouped(parts.GetRange(i, length)))})");
            i += length * times;
        }
        return grouped;
    }



    public static string ColorOf(string own, string fallback) => own == "" ? fallback : own;



    // a die's colour as it's drawn: a negative die's inverted (its own, or the widget's)
    public static string ColorFor(DieFaces faces, string own, string fallback) => faces.IsNegative ? Invert(ColorOf(own, fallback)) : ColorOf(own, fallback);



    // "#RRGGBB" with each channel flipped (red becomes cyan)
    public static string Invert(string color) =>
        WidgetOptionList.ParseColor(color) is { } hex ? $"#{0xFFFFFF - int.Parse(hex[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture):X6}" : color;



    private static List<DieData> DefaultDice() => [new() { Sides = 6 }, new() { Sides = 6 }];



    private static bool IsColorOrEmpty(string? color) => string.IsNullOrWhiteSpace(color) || WidgetOptionList.ParseColor(color) != null;



    private void Apply(DiceChanges changes)
    {
        var changed = false;
        void Set<T>(ref T field, T? value) where T : notnull
        {
            if (value is null || value.Equals(field)) return;
            field = value;
            changed = true;
        }

        if (changes.Dice is { } dice)
        {
            _dice = dice.Select(d =>
            {
                var die = d.Copy();
                die.Color = WidgetOptionList.ParseColor(d.Color ?? "") ?? "";
                die.NumberColor = WidgetOptionList.ParseColor(d.NumberColor ?? "") ?? "";
                return die;
            }).ToList();
            changed = true;
        }
        if (changes.RollSeconds is { } roll) Set(ref _rollSeconds, roll);
        if (changes.ShowSeconds is { } show) Set(ref _showSeconds, show);
        if (changes.DieSize is { } size) Set(ref _dieSize, size);
        Set(ref _color, changes.Color is { } color ? WidgetOptionList.ParseColor(color) : null);
        Set(ref _numberColor, changes.NumberColor is { } numberColor ? WidgetOptionList.ParseColor(numberColor) : null);
        if (changes.BoardWidth is { } width) Set(ref _boardWidth, width);
        if (changes.BoardHeight is { } height) Set(ref _boardHeight, height);
        if (changes.ShowTotal is { } total) Set(ref _showTotal, total);
        Set(ref _hitSound, changes.HitSound?.Trim());
        Set(ref _landSound, changes.LandSound?.Trim());
        if (changes.HitVolume is { } hit) Set(ref _hitVolume, hit);
        if (changes.LandVolume is { } land) Set(ref _landVolume, land);
        Set(ref _outputDevice, changes.OutputDevice is { } device ? (device.Trim() == "" ? "Default" : device.Trim()) : null);
        if (changed) RaiseSettingsChanged();
    }



    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
