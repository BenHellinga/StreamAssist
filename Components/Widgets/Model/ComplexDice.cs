using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace StreamAssist.Components.Widgets.Model;



// a flat die's shape, rolled along a line: its corners round its middle (anticlockwise; edge e runs from corner e to
// corner e + 1), what each edge says before it's relabelled (0: no number), how hard it is to turn about its middle
// (Inertia, per unit of mass) and how much of its spin it loses a second on the ground (Drag). A d3 and up is a
// regular polygon; a d2 a coin seen edge on (a thin rectangle: 1 and 2 on its flat sides, its rim numberless); a d1 a
// circle, the flat die with one face (its whole rim says 1, written in three places; it lands however it lands)
public sealed class PolygonShape
{
    // private

    private const double CoinThickness = 0.18;   // half of it, as a share of its half width
    private const int CircleCorners = 24;

    private static readonly ConcurrentDictionary<int, PolygonShape> Shapes = new();



    // public

    public int Sides { get; }
    public IReadOnlyList<(double X, double Y)> Corners { get; }
    public IReadOnlyList<int> Labels { get; }
    public double Inertia { get; }
    public double Drag { get; }
    public int Edges => Corners.Count;
    public bool LandsAnyway => Sides == 1;
    public IReadOnlyList<int> Numbered { get; } // the edges with a number, in order round it



    private PolygonShape(int sides, IReadOnlyList<(double, double)> corners, IReadOnlyList<int> labels, double inertia, double drag)
    {
        Sides = sides;
        Corners = corners;
        Labels = labels;
        Inertia = inertia;
        Drag = drag;
        Numbered = [.. Enumerable.Range(0, labels.Count).Where(e => labels[e] > 0)];
    }



    // public api

    public static PolygonShape For(int sides) => Shapes.GetOrAdd(sides, Build);



    // the way an edge faces, out from its middle (radians)
    public double NormalAngle(int edge)
    {
        var (a, b) = (Corners[edge], Corners[(edge + 1) % Edges]);
        return Math.Atan2(-(b.X - a.X), b.Y - a.Y);
    }



    public (double X, double Y) Middle(int edge)
    {
        var (a, b) = (Corners[edge], Corners[(edge + 1) % Edges]);
        return ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
    }



    // private

    private static PolygonShape Build(int sides)
    {
        if (sides == 1)
        {
            var corners = Enumerable.Range(0, CircleCorners).Select(k => (Math.Cos(Math.Tau * k / CircleCorners), Math.Sin(Math.Tau * k / CircleCorners))).ToList();
            var labels = Enumerable.Range(0, CircleCorners).Select(e => e % (CircleCorners / 3) == 0 ? 1 : 0).ToList();
            return new PolygonShape(1, corners, labels, 0.5, 0.8);
        }
        if (sides == 2)
        {
            const double h = CoinThickness;
            return new PolygonShape(2, [(1, -h), (1, h), (-1, h), (-1, -h)], [0, 1, 0, 2], (1 + h * h) / 3, 0.15);
        }
        var regular = Enumerable.Range(0, sides).Select(k => (Math.Cos(Math.Tau * k / sides), Math.Sin(Math.Tau * k / sides))).ToList();
        return new PolygonShape(sides, regular, [.. Enumerable.Range(1, sides)], 0.5, 0.15);
    }
}



// one part of a complex die (its real or its imaginary part): a flat die rolling under its own gravity in its own
// plane. Its shape, its sides as asked (6, 5.5, -4: a decimal one's shape has the next whole number of sides, a
// negative one's numbers are negative), decimal places, its number (Result, picked fairly), what each edge says
// (Labels[edge]; 0: nothing; 1 up in order round it, so the edge it landed on says Result's whole part and the next
// numbered one the number after it), the edge it landed on, how far it's drawn tipped towards that next edge the whole
// roll (Lean, radians: a decimal result balances between them) and when in the roll it settles
public sealed record DicePart(PolygonShape Shape, double Sides, int Places, double Result, IReadOnlyList<int> Labels, int Landed, double Lean, double SettleSeconds)
{
    public int Edges => Labels.Count;

    // what an edge says, with its sign ("" for none)
    public string Number(int edge) => Labels[edge] == 0 ? "" : (Sides < 0 ? "-" : "") + Labels[edge];
}



// a complex die's faces: its two parts, and its tumble through 4D: Tumbles full turns in each of the four planes that
// mix one part's with the other's (x-z, x-w, y-z, y-w), slowing until both parts have settled (then it's the two
// shapes squarely), and its turn about the view's up (Yaw, after Spin more radians that slow the same way)
public sealed record ComplexFaces(DicePart Real, DicePart Imaginary, IReadOnlyList<int> Tumbles, double Yaw, double Spin)
{
    public string Text => DiceNumbers.Complex(Real.Result, Imaginary.Result, Real.Places, Imaginary.Places);

    public double TumbleSeconds => Math.Max(Real.SettleSeconds, Imaginary.SettleSeconds);



    // a resting complex die: both parts on their highest numbers
    public static ComplexFaces Resting(double real, int realPlaces, double imaginary, int imaginaryPlaces) =>
        new(Polygon.RestingPart(real, realPlaces), Polygon.RestingPart(imaginary, imaginaryPlaces), [0, 0, 0, 0], 0.5, 0);
}



// how a complex die is turned right now: each part's shape (Alpha, Beta: radians, its lean included), how far through
// its tumble it is (Turn, 0 to 1: done) and whether each part has landed (its face filled in)
public readonly record struct Tumble(double Alpha, double Beta, double Turn, bool RealDown, bool ImaginaryDown);



// a flat die (PolygonShape) rolling along a line: pivoting on its lowest corner, tipped by gravity, losing some of its
// spin each time another corner comes down (some goes into the ground) until it stays down on an edge
public static class Polygon
{
    // private

    private const double Gravity = 45;          // tipping a regular polygon over a corner: its spin changes this much a second, at most, times 1.5 / (inertia + its corner's distance squared)
    private const double StopBelow = 0.5;       // coming down slower than this (radians a second), it stays
    private const double MaxSeconds = 8;
    private const int MaxTries = 20;            // a coin that stands on its rim is rolled again
    private const double MinKeep = 0.35;        // of its spin, at least, tipping on over a corner



    // public

    public const double SampleSeconds = 1.0 / 60;



    // public api

    // a flat die thrown along a line, tipping over its corners, slowing each time another comes down, until it stays
    // down on an edge with a number (a coin on its rim is thrown again; past MaxTries it's laid on its nearest face).
    // Its turn every SampleSeconds (corner k at that turn plus its own angle) and the edge it landed on
    public static (double[] Turns, int Landed) Roll(PolygonShape shape, Random random)
    {
        for (var attempt = 1; ; attempt++)
        {
            var (turns, landed) = RollOnce(shape, random);
            if (shape.LandsAnyway || shape.Labels[landed] > 0) return (turns, landed);
            if (attempt < MaxTries) continue;

            var last = turns[^1];
            var face = shape.Numbered.MinBy(e => Math.Abs(Math.IEEERemainder(last + shape.NormalAngle(e) + Math.PI / 2, Math.Tau)));
            return ([.. turns, last - Math.IEEERemainder(last + shape.NormalAngle(face) + Math.PI / 2, Math.Tau)], face);
        }
    }



    // the edge facing down at that turn
    public static int Down(double turn, PolygonShape shape) => Enumerable.Range(0, shape.Edges)
        .MinBy(e => Math.Abs(Math.IEEERemainder(turn + shape.NormalAngle(e) + Math.PI / 2, Math.Tau)));



    // a part with number result landed on edge landed: its numbered edges relabelled 1 up round it from there, tipped
    // towards the next one as far as result is past its whole part (a d1's all say 1)
    public static DicePart Part(PolygonShape shape, double sides, int places, double result, int landed, double settleSeconds)
    {
        var labels = shape.Labels.ToArray();
        if (shape.LandsAnyway) return new DicePart(shape, sides, places, result, labels, landed, 0, settleSeconds);

        var number = Math.Abs(result);
        var whole = (int)Math.Floor(number + 1e-9);
        var (numbered, at) = (shape.Numbered, shape.Numbered.ToList().IndexOf(landed));
        for (var m = 0; m < numbered.Count; m++) labels[numbered[(at + m) % numbered.Count]] = (whole - 1 + m) % numbered.Count + 1;
        var share = whole < numbered.Count ? number - whole : 0;
        var next = numbered[(at + 1) % numbered.Count];
        var over = Mod(shape.NormalAngle(next) - shape.NormalAngle(landed), Math.Tau); // turning the other way by this brings next down
        return new DicePart(shape, sides, places, result, labels, landed, -share * over, settleSeconds);
    }



    // a part resting on its highest number
    public static DicePart RestingPart(double sides, int places)
    {
        var shape = PolygonShape.For(DiceNumbers.ShapeOf(sides));
        var top = shape.LandsAnyway ? 1 : shape.Numbered.Count;
        return Part(shape, sides, places, Math.Sign(sides) * top, shape.Numbered[0], 0);
    }



    // the turn that has a part's landed edge facing down
    public static double RestingTurn(DicePart part) => -Math.PI / 2 - part.Shape.NormalAngle(part.Landed);



    // simulating

    private static (double[] Turns, int Landed) RollOnce(PolygonShape shape, Random random)
    {
        (double X, double Y) Corner(int k, double turn)
        {
            var (x, y) = shape.Corners[k];
            var (c, s) = (Math.Cos(turn), Math.Sin(turn));
            return (c * x - s * y, s * x + c * y);
        }

        // pivoting on its lowest corner, spun hard enough to tip over a few
        var turn = random.NextDouble() * Math.Tau;
        var pivot = Enumerable.Range(0, shape.Edges).MinBy(k => Corner(k, turn).Y);
        var reach = shape.Corners.Max(c => Math.Sqrt(c.X * c.X + c.Y * c.Y));
        var over = Math.Sqrt(2 * Gravity * reach / (shape.Inertia + reach * reach) * (1 - Math.Cos(Math.PI / shape.Edges))); // just enough to tip over a corner
        var spin = (random.Next(2) * 2 - 1) * Math.Max(over, 1) * (1.6 + random.NextDouble() * 2.4);

        var turns = new List<double> { turn };
        var settled = false;
        const double step = SampleSeconds / 10;
        while (!settled && turns.Count < MaxSeconds / SampleSeconds)
        {
            for (var s = 0; s < 10 && !settled; s++)
            {
                // gravity tips it about its pivot: its middle is -corner from the pivot
                var (px, py) = Corner(pivot, turn);
                spin += Gravity * px / (shape.Inertia + px * px + py * py) * step;
                spin *= 1 - shape.Drag * step;
                turn += spin * step;

                // another corner comes down below the pivot: it's the pivot now, and it's slower
                (px, py) = Corner(pivot, turn);
                var (hit, lowest) = (-1, py - 1e-12);
                for (var k = 0; k < shape.Edges; k++)
                    if (k != pivot && Corner(k, turn).Y < lowest) (hit, lowest) = (k, Corner(k, turn).Y);
                if (hit < 0) continue;

                var (hx, hy) = Corner(hit, turn);
                // its spin about the new pivot (angular momentum kept; a triangle would stop dead, so tipping on over keeps
                // at least MinKeep; a coin slapping down flat bounces back, slower)
                var keep = (shape.Inertia + px * hx + py * hy) / (shape.Inertia + hx * hx + hy * hy);
                spin *= keep >= 0 ? Math.Max(MinKeep, keep) : keep;
                if (Math.Abs(spin) < StopBelow) // down on the edge between them: laid flat
                {
                    var along = Math.Atan2(shape.Corners[hit].Y - shape.Corners[pivot].Y, shape.Corners[hit].X - shape.Corners[pivot].X);
                    turn = Math.Round((turn + along) / Math.PI) * Math.PI - along;
                    settled = true;
                }
                pivot = hit;
            }
            turns.Add(turn);
        }
        if (!settled) // never in practice: laid on its nearest edge
        {
            var nearest = Down(turn, shape);
            turns.Add(turn - Math.IEEERemainder(turn + shape.NormalAngle(nearest) + Math.PI / 2, Math.Tau));
        }
        return ([.. turns], Down(turns[^1], shape));
    }



    private static double Mod(double value, double by) => (value % by + by) % by;
}



// a complex die drawn: a duoprism, the real shape (in x-y) times the imaginary one (in z-w), a 4D shape whose corners
// are every pair of corners (j, k). Its real faces (one for each real edge) are prisms of the imaginary shape, its
// imaginary faces prisms of the real one; every real face meets every imaginary one at a rectangle. Tumbled through
// 4D, seen in perspective along w (the 4th axis: nearer is bigger), turned about the view's up and tipped towards the
// viewer, then drawn top down. The page draws it the same way
public static class Duoprism
{
    public const double Distance = 2.8;    // the viewer along w
    public const double Pitch = 0.45;      // radians tipped towards the viewer
    public const double Scale = 0.75;      // its size as a share of a die's radius
    public const double LabelOffset = 0.45; // imaginary numbers sit this far off its middle (otherwise they'd all be on one line through it)
    public const string ImaginaryColor = "#7C5CFF";

    private static readonly (int A, int B)[] Planes = [(0, 2), (0, 3), (1, 2), (1, 3)];



    // a point drawn: across and down from the die's middle (in its radii), how near the viewer, how near along w
    public readonly record struct Point2(double X, double Y, double Depth, double Near);



    // every corner (index j * imaginary corners + k), and where each real and imaginary edge's number goes
    public static (Point2[] Corners, Point2[] RealNumbers, Point2[] ImaginaryNumbers) Project(ComplexFaces faces, Tumble pose)
    {
        var (real, imaginary) = (faces.Real.Shape, faces.Imaginary.Shape);
        var rotations = Planes.Select((plane, i) => (plane.A, plane.B, Math.Cos(Math.Tau * faces.Tumbles[i] * pose.Turn), Math.Sin(Math.Tau * faces.Tumbles[i] * pose.Turn))).ToArray();
        var yaw = faces.Yaw + faces.Spin * (1 - pose.Turn);
        var (cy, sy, cp, sp) = (Math.Cos(yaw), Math.Sin(yaw), Math.Cos(Pitch), Math.Sin(Pitch));

        Point2 At(double x, double y, double z, double w)
        {
            Span<double> v = [x, y, z, w];
            foreach (var (a, b, c, s) in rotations) (v[a], v[b]) = (c * v[a] - s * v[b], s * v[a] + c * v[b]);
            var near = Distance / (Distance - v[3]);
            var (px, py, pz) = (v[0] * near, v[1] * near, v[2] * near);
            (px, pz) = (cy * px + sy * pz, -sy * px + cy * pz);
            (py, pz) = (cp * py - sp * pz, sp * py + cp * pz);
            return new Point2(px * Scale, -py * Scale, pz, near);
        }

        static (double X, double Y) Turned((double X, double Y) p, double turn) =>
            (Math.Cos(turn) * p.X - Math.Sin(turn) * p.Y, Math.Sin(turn) * p.X + Math.Cos(turn) * p.Y);

        var (p, q) = (real.Edges, imaginary.Edges);
        var corners = new Point2[p * q];
        for (var j = 0; j < p; j++)
            for (var k = 0; k < q; k++)
            {
                var (a, b) = (Turned(real.Corners[j], pose.Alpha), Turned(imaginary.Corners[k], pose.Beta));
                corners[j * q + k] = At(a.X, a.Y, b.X, b.Y);
            }

        var realNumbers = Enumerable.Range(0, p).Select(e => Turned(real.Middle(e), pose.Alpha)).Select(m => At(m.X, m.Y, 0, 0)).ToArray();
        var (ox, oy) = (LabelOffset * Math.Cos(pose.Alpha), LabelOffset * Math.Sin(pose.Alpha));
        var imaginaryNumbers = Enumerable.Range(0, q).Select(e => Turned(imaginary.Middle(e), pose.Beta)).Select(m => At(ox, oy, m.X, m.Y)).ToArray();
        return (corners, realNumbers, imaginaryNumbers);
    }



    // how far through its tumble: fast at first, slowing to a stop
    public static double Ease(double progress) => 1 - Math.Pow(1 - Math.Clamp(progress, 0, 1), 2.5);
}
