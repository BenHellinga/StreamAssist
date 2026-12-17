using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace StreamAssist.Components.Widgets.Model;



// a point or direction in a die's space: x right, y down (like the screen), z towards the viewer
public readonly record struct V3(double X, double Y, double Z)
{
    public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static V3 operator *(V3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    public double Dot(V3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public V3 Cross(V3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Length => Math.Sqrt(Dot(this));
    public V3 Normalized => this * (1 / Length);
}



// a rotation as a 3x3 matrix, row by row (what the page gets too, so both turn a die the same way)
public readonly record struct Mat3(double M11, double M12, double M13, double M21, double M22, double M23, double M31, double M32, double M33)
{
    public static readonly Mat3 Identity = new(1, 0, 0, 0, 1, 0, 0, 0, 1);

    public V3 Apply(V3 v) => new(M11 * v.X + M12 * v.Y + M13 * v.Z, M21 * v.X + M22 * v.Y + M23 * v.Z, M31 * v.X + M32 * v.Y + M33 * v.Z);

    public static Mat3 operator *(Mat3 a, Mat3 b) => new(
        a.M11 * b.M11 + a.M12 * b.M21 + a.M13 * b.M31, a.M11 * b.M12 + a.M12 * b.M22 + a.M13 * b.M32, a.M11 * b.M13 + a.M12 * b.M23 + a.M13 * b.M33,
        a.M21 * b.M11 + a.M22 * b.M21 + a.M23 * b.M31, a.M21 * b.M12 + a.M22 * b.M22 + a.M23 * b.M32, a.M21 * b.M13 + a.M22 * b.M23 + a.M23 * b.M33,
        a.M31 * b.M11 + a.M32 * b.M21 + a.M33 * b.M31, a.M31 * b.M12 + a.M32 * b.M22 + a.M33 * b.M32, a.M31 * b.M13 + a.M32 * b.M23 + a.M33 * b.M33);

    // turning by angle (radians) around an axis (Rodrigues' formula)
    public static Mat3 Rotation(V3 axis, double angle)
    {
        var (x, y, z) = (axis.X, axis.Y, axis.Z);
        var (c, s) = (Math.Cos(angle), Math.Sin(angle));
        var t = 1 - c;
        return new(t * x * x + c, t * x * y - s * z, t * x * z + s * y,
                   t * x * y + s * z, t * y * y + c, t * y * z - s * x,
                   t * x * z - s * y, t * y * z + s * x, t * z * z + c);
    }

    public double[] ToArray() => [M11, M12, M13, M21, M22, M23, M31, M32, M33];
}



// a rotation as a unit quaternion (how the physics turns a die; the page gets these too)
public readonly record struct Quat(double W, double X, double Y, double Z)
{
    public double Dot(Quat b) => W * b.W + X * b.X + Y * b.Y + Z * b.Z;
    public Quat Negated => new(-W, -X, -Y, -Z);

    // turning by angle (radians) around an axis
    public static Quat Rotation(V3 axis, double angle) =>
        new(Math.Cos(angle / 2), axis.X * Math.Sin(angle / 2), axis.Y * Math.Sin(angle / 2), axis.Z * Math.Sin(angle / 2));

    // b's turn, then a's
    public static Quat operator *(Quat a, Quat b) => new(
        a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z,
        a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
        a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
        a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W);

    // the same turn as a matrix
    public Mat3 ToMat3() => new(
        1 - 2 * (Y * Y + Z * Z), 2 * (X * Y - W * Z), 2 * (X * Z + W * Y),
        2 * (X * Y + W * Z), 1 - 2 * (X * X + Z * Z), 2 * (Y * Z - W * X),
        2 * (X * Z - W * Y), 2 * (Y * Z + W * X), 1 - 2 * (X * X + Y * Y));

    // part way from a to b (a normalised lerp: close enough between samples this near)
    public static Quat Lerp(Quat a, Quat b, double t)
    {
        if (a.Dot(b) < 0) b = b.Negated;
        var q = new Quat(a.W + (b.W - a.W) * t, a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
        var length = Math.Sqrt(q.Dot(q));
        return new(q.W / length, q.X / length, q.Y / length, q.Z / length);
    }
}



// one face of a die: its corners (indexes into the shape's vertices, anticlockwise seen from outside), its number (0 for
// none: a coin's rim, a prism's ends), its middle, the way it faces, which way its number's top points (towards a corner,
// or an edge for a square), and how big a number fits (the distance from its middle to its nearest edge)
public sealed record DieFace(int[] Corners, int Label, V3 Center, V3 Normal, V3 Up, double Size)
{
    // the direction its number's text runs along (left to right)
    public V3 Right => Normal.Cross(Up);
}



// the shape of a die with that many sides, as big as fits in a radius of 1 (a coin half that): d0 just a 0 (Glyph) on an
// invisible puck that slides and spins but never tumbles, d1 a thick Möbius strip (one side, so always a 1; IsMesh: not
// convex), d2 a coin (a smooth rim), d3 a triangular prism, d4, d6,
// d8, d12 and d20 the usual solids, other even dice up to d24 d10-like (trapezohedrons, every face a kite), everything
// else (odd ones, and from d26) a ball of evenly spread faces. Each is the space inside one plane per face, so every
// numbered face is really there. Numbers are paired so opposite faces add up to sides + 1, like real dice. A die between
// d0 and d1 (a d0.75) is part of the d1's strip, as much of it as the number it rolled (Strip: 0.3 is 30% of the way
// round), its ends open and capped
public sealed class DieShape
{
    // private



    private static readonly ConcurrentDictionary<int, DieShape> Shapes = new();
    private readonly Dictionary<int, DieFace> _byLabel;



    // public



    public int Sides { get; }
    public string Key { get; } // tells shapes apart where they're sent once each (the page): its sides, or a part strip's share
    public double Size { get; } // how far its farthest corner is from its middle (1, a coin's 0.5)
    public bool IsMesh { get; }
    public string? Glyph { get; } // a d0's "0": drawn as just that text, turned flat on the table (its shape is the puck)
    public bool SmoothRim => Sides == 2; // a coin's rim is drawn as one curve, no lines between its faces
    public bool LandsAnyway => IsMesh || Glyph != null; // no face to land on: it's its number however it ends up // not convex (a d0's 0, a d1's strip): drawn far to near, and lands however it lands
    public IReadOnlyList<V3> Vertices { get; }
    public IReadOnlyList<DieFace> Faces { get; }



    // constructor



    private DieShape(int sides, IReadOnlyList<V3> vertices, IReadOnlyList<DieFace> faces, bool isMesh = false, string? glyph = null, string? key = null)
    {
        Sides = sides;
        Key = key ?? sides.ToString(System.Globalization.CultureInfo.InvariantCulture);
        IsMesh = isMesh;
        Glyph = glyph;
        Size = vertices.Max(v => v.Length);
        Vertices = vertices;
        Faces = faces;
        _byLabel = faces.Where(f => f.Label > 0).GroupBy(f => f.Label).ToDictionary(g => g.Key, g => g.First()); // a d1's two: the first
    }



    // public api



    // made once per number of sides, then kept
    public static DieShape For(int sides) => Shapes.GetOrAdd(sides, Build);



    // part of the d1's strip: share of the way round (0 to 1; a share under SmallestStrip is a sliver that big), as thick
    // and wide as the whole strip and turning the same half turn per round, its middle at its own middle. Made each time
    // (any share can come up)
    public static DieShape Strip(double share)
    {
        var part = Math.Clamp(share, SmallestStrip, 1);
        var count = Math.Max(1, (int)Math.Ceiling(StripRound * part));
        var rings = Enumerable.Range(0, count + 1).Select(i => StripRing(Math.Tau * part * i / count)).ToList();
        var scale = 1 / Scale([.. Enumerable.Range(0, StripRound).Select(i => StripRing(Math.Tau * i / StripRound))]); // the whole strip's
        var middle = rings.SelectMany(r => r).Aggregate(new V3(0, 0, 0), (sum, v) => sum + v) * (1.0 / (rings.Count * 4));
        var scaled = rings.SelectMany(r => r).Select(v => (v - middle) * scale).ToList();

        // the band's four sides between each two rings (facing out from the band's middle), then its two cut ends
        var faces = new List<DieFace>();
        V3 Centre(int i) => Enumerable.Range(0, 4).Aggregate(new V3(0, 0, 0), (sum, k) => sum + scaled[i * 4 + k]) * 0.25;
        for (var i = 0; i < count; i++)
            for (var k = 0; k < 4; k++)
            {
                int[] corners = [i * 4 + k, (i + 1) * 4 + k, (i + 1) * 4 + (k + 1) % 4, i * 4 + (k + 1) % 4];
                var normal = (scaled[corners[2]] - scaled[corners[0]]).Cross(scaled[corners[3]] - scaled[corners[1]]).Normalized;
                var center = corners.Aggregate(new V3(0, 0, 0), (sum, c) => sum + scaled[c]) * 0.25;
                if (normal.Dot(center - (Centre(i) + Centre(i + 1)) * 0.5) < 0) normal = normal * -1;
                faces.Add(Face(corners, 0, normal, scaled));
            }
        faces.Add(Face([3, 2, 1, 0], 0, (Centre(0) - Centre(1)).Normalized, scaled));
        faces.Add(Face([.. Enumerable.Range(count * 4, 4)], 0, (Centre(count) - Centre(count - 1)).Normalized, scaled));
        return new DieShape(1, scaled, faces, isMesh: true, key: "strip " + part.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture));
    }



    public DieFace FaceOf(int label) => _byLabel[label];



    // how a die lands with that face towards the viewer, its number upright, turned by tilt (radians) on the table
    public static Mat3 Resting(DieFace face, double tilt)
    {
        // the face's own directions (right, up, out) go to the screen's (right, up = -y, towards the viewer), turned by tilt
        var (r, u, n) = (face.Right, face.Up, face.Normal);
        var (c, s) = (Math.Cos(tilt), Math.Sin(tilt));
        V3 ex = new(c, s, 0), ey = new(s, -c, 0), ez = new(0, 0, 1);

        // R = T * B^T: B's columns are the face's directions, T's the screen's
        double At(V3 t, V3 b, int i, int j) => Get(t, i) * Get(b, j);
        double M(int i, int j) => At(ex, r, i, j) + At(ey, u, i, j) + At(ez, n, i, j);
        return new(M(0, 0), M(0, 1), M(0, 2), M(1, 0), M(1, 1), M(1, 2), M(2, 0), M(2, 1), M(2, 2));
    }



    // building



    private static DieShape Build(int sides)
    {
        if (sides == 0) return Puck();
        if (sides == 1) return Mobius();
        var planes = Planes(sides);
        var vertices = new List<V3>();
        var faces = new List<(int[] Corners, bool Numbered, V3 Normal)>();

        int VertexOf(V3 p)
        {
            for (var i = 0; i < vertices.Count; i++)
                if ((vertices[i] - p).Length < 1e-6) return i;
            vertices.Add(p);
            return vertices.Count - 1;
        }

        for (var i = 0; i < planes.Count; i++)
        {
            var polygon = FacePolygon(planes, i);
            var corners = new List<int>();
            foreach (var index in polygon.Select(VertexOf))
                if (corners.Count == 0 || (corners[^1] != index && corners[0] != index)) corners.Add(index);
            if (corners.Count >= 3) faces.Add((corners.ToArray(), planes[i].Numbered, planes[i].Normal));
        }

        // as big as fits in a radius of 1
        var scale = 1 / vertices.Max(v => v.Length) * (sides == 2 ? 0.5 : 1); // a coin is half the size of the others
        var scaled = vertices.Select(v => v * scale).ToList();

        var labels = Labels(faces.Select(f => (f.Numbered, f.Normal)).ToList(), sides);
        var built = faces.Select((f, i) => Face(f.Corners, labels[i], f.Normal, scaled)).ToList();
        return new DieShape(sides, scaled, built);
    }



    // one plane per face: its outward direction, how far out it is, and whether it gets a number
    private static List<(V3 Normal, double Distance, bool Numbered)> Planes(int sides)
    {
        var planes = new List<(V3, double, bool)>();
        void Add(V3 normal, double distance = 1, bool numbered = true) => planes.Add((normal.Normalized, distance, numbered));
        var phi = (1 + Math.Sqrt(5)) / 2;

        switch (sides)
        {
            case 2: // a coin: two numbered sides, a rim of 64 (drawn as one curve)
                Add(new(0, 0, 1), 0.22);
                Add(new(0, 0, -1), 0.22);
                for (var k = 0; k < 64; k++) Add(new(Math.Cos(k * Math.Tau / 64), Math.Sin(k * Math.Tau / 64), 0), 1, false);
                break;

            case 3: // a triangular prism: three numbered sides, plain ends
                for (var k = 0; k < 3; k++) Add(new(Math.Cos(Math.PI / 2 + k * 2 * Math.PI / 3), Math.Sin(Math.PI / 2 + k * 2 * Math.PI / 3), 0), 0.5);
                Add(new(0, 0, 1), 0.85, false);
                Add(new(0, 0, -1), 0.85, false);
                break;

            case 4:
                foreach (var v in new V3[] { new(1, 1, 1), new(1, -1, -1), new(-1, 1, -1), new(-1, -1, 1) }) Add(v);
                break;

            case 6:
                foreach (var v in new V3[] { new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1) }) Add(v);
                break;

            case 8:
                foreach (var x in new[] { -1, 1 }) foreach (var y in new[] { -1, 1 }) foreach (var z in new[] { -1, 1 }) Add(new(x, y, z));
                break;

            case 12: // a dodecahedron's faces point at an icosahedron's corners
                foreach (var a in new[] { -1, 1 }) foreach (var b in new[] { -phi, phi })
                {
                    Add(new(0, a, b));
                    Add(new(a, b, 0));
                    Add(new(b, 0, a));
                }
                break;

            case 20: // an icosahedron's faces point at a dodecahedron's corners
                foreach (var x in new[] { -1, 1 }) foreach (var y in new[] { -1, 1 }) foreach (var z in new[] { -1, 1 }) Add(new(x, y, z));
                foreach (var a in new[] { -1 / phi, 1 / phi }) foreach (var b in new[] { -phi, phi })
                {
                    Add(new(0, a, b));
                    Add(new(a, b, 0));
                    Add(new(b, 0, a));
                }
                break;

            case >= 10 and <= 24 when sides % 2 == 0: // a trapezohedron: kites round a top and a bottom point, like a d10
                var n = sides / 2;
                var tilt = 40 * Math.PI / 180;
                for (var k = 0; k < n; k++)
                {
                    var top = 2 * Math.PI * k / n;
                    var bottom = top + Math.PI / n;
                    Add(new(Math.Cos(tilt) * Math.Cos(top), Math.Cos(tilt) * Math.Sin(top), Math.Sin(tilt)));
                    Add(new(Math.Cos(tilt) * Math.Cos(bottom), Math.Cos(tilt) * Math.Sin(bottom), -Math.Sin(tilt)));
                }
                break;

            default: // evenly spread over a ball (a Fibonacci spiral): every plane touches the ball, so every one is a face
                var golden = Math.PI * (3 - Math.Sqrt(5));
                for (var k = 0; k < sides; k++)
                {
                    var z = 1 - 2 * (k + 0.5) / sides;
                    var ring = Math.Sqrt(1 - z * z);
                    Add(new(ring * Math.Cos(k * golden), ring * Math.Sin(k * golden), z));
                }
                break;
        }
        return planes;
    }



    // a d1: a Möbius strip, a thin band with a half twist, as a solid (a flat rectangle swept round a circle, turning half
    // way round as it goes). A 1 is printed on both wide sides where the band lies flat (facing up or down when the ring
    // lies on the table), standing across the band
    private const int StripRound = 64; // rings round the whole strip
    private const double StripHalf = 0.45, StripThick = 0.078; // half the band's width and thickness (a quarter of a full-size coin's), its middle circle's radius being 1
    public const double SmallestStrip = 0.02; // the least of a strip a part one is (one that rolled 0: a sliver)



    // the band's four corners u radians round the strip
    private static V3[] StripRing(double u)
    {
        (double V, double W)[] section = [(-StripHalf, -StripThick), (StripHalf, -StripThick), (StripHalf, StripThick), (-StripHalf, StripThick)];
        var outward = new V3(Math.Cos(u), Math.Sin(u), 0);
        var across = outward * Math.Cos(u / 2) + new V3(0, 0, Math.Sin(u / 2)); // the band's width, turning half a turn
        var through = outward * -Math.Sin(u / 2) + new V3(0, 0, Math.Cos(u / 2)); // its thickness
        return [.. section.Select(c => outward + across * c.V + through * c.W)];
    }



    private static DieShape Mobius()
    {
        const double half = StripHalf;
        var rings = Enumerable.Range(0, StripRound).Select(i => StripRing(Math.Tau * i / StripRound)).ToList();

        // round once, the rectangle has turned half a turn: each corner meets the opposite one
        return Solid(1, rings, twist: 2, (face, i, k, scaled) =>
        {
            if (i != 0 || k is not (0 or 2)) return face; // the wide sides (0 underneath, 2 on top) where the band lies flat
            var acrossBand = (scaled[face.Corners[3]] - scaled[face.Corners[0]]).Length > 0.2
                ? scaled[face.Corners[3]] - scaled[face.Corners[0]] : scaled[face.Corners[1]] - scaled[face.Corners[0]];
            acrossBand = (acrossBand - face.Normal * acrossBand.Dot(face.Normal)).Normalized;
            return face with { Label = 1, Up = acrossBand, Size = half * 0.8 / Scale(rings) };
        });
    }



    // a d0: just a 0 (Glyph), riding an invisible puck (a short wide cylinder, about as big as the 0 is drawn) that the
    // physics keeps flat. Its one face is the puck's top, only there for the physics' sake (it's never drawn)
    private static DieShape Puck()
    {
        const int round = 24;
        const double radius = 0.27, half = 0.05;
        var vertices = new List<V3>();
        foreach (var z in new[] { half, -half })
            for (var k = 0; k < round; k++)
                vertices.Add(new V3(radius * Math.Cos(Math.Tau * k / round), radius * Math.Sin(Math.Tau * k / round), z));
        var top = Face([.. Enumerable.Range(0, round)], 0, new V3(0, 0, 1), vertices);
        return new DieShape(0, vertices, [top], glyph: "0");
    }



    // a solid tube: rings of corners round a loop (each ring's corners in order round it), the last joined back to the
    // first with its corners moved on by twist; one quad between each two rings for each two corners, facing out from
    // the tube's middle. As big as fits in a radius of 1; label decides each face's number (i: its ring, k: its corner)
    private static DieShape Solid(int sides, List<V3[]> rings, int twist, Func<DieFace, int, int, List<V3>, DieFace> label)
    {
        var count = rings[0].Length;
        var scale = 1 / Scale(rings);
        var scaled = rings.SelectMany(r => r).Select(v => v * scale).ToList();
        int Index(int i, int k) => i == rings.Count ? (k + twist) % count : i * count + k % count;
        V3 Middle(int i) => rings[i % rings.Count].Aggregate(new V3(0, 0, 0), (sum, v) => sum + v) * (scale / count);

        var faces = new List<DieFace>();
        for (var i = 0; i < rings.Count; i++)
            for (var k = 0; k < count; k++)
            {
                int[] corners = [Index(i, k), Index(i + 1, k), Index(i + 1, k + 1), Index(i, k + 1)];
                // from its diagonals: a twisted quad's average (one corner's edges lean with the twist)
                var normal = (scaled[corners[2]] - scaled[corners[0]]).Cross(scaled[corners[3]] - scaled[corners[1]]).Normalized;
                var center = corners.Aggregate(new V3(0, 0, 0), (sum, c) => sum + scaled[c]) * 0.25;
                if (normal.Dot(center - (Middle(i) + Middle(i + 1)) * 0.5) < 0) normal = normal * -1;
                faces.Add(label(Face(corners, 0, normal, scaled), i, k, scaled));
            }
        return new DieShape(sides, scaled, faces, isMesh: true);
    }



    private static double Scale(List<V3[]> rings) => rings.SelectMany(r => r).Max(v => v.Length);



    // the face a plane makes: a big square on it, cut down by every other plane
    internal static List<V3> FacePolygon(List<(V3 Normal, double Distance, bool Numbered)> planes, int index)
    {
        var (normal, distance, _) = planes[index];
        var a = (Math.Abs(normal.X) < 0.9 ? new V3(1, 0, 0) : new V3(0, 1, 0)).Cross(normal).Normalized;
        var b = normal.Cross(a);
        var middle = normal * distance;
        var polygon = new List<V3> { middle + (a + b) * 10, middle + (b - a) * 10, middle - (a + b) * 10, middle + (a - b) * 10 };

        for (var j = 0; j < planes.Count && polygon.Count > 0; j++)
        {
            if (j == index) continue;
            var (cut, limit, _) = planes[j];
            var kept = new List<V3>();
            for (var i = 0; i < polygon.Count; i++)
            {
                var p = polygon[i];
                var q = polygon[(i + 1) % polygon.Count];
                var dp = cut.Dot(p) - limit;
                var dq = cut.Dot(q) - limit;
                if (dp <= 1e-9) kept.Add(p);
                if ((dp < -1e-9 && dq > 1e-9) || (dp > 1e-9 && dq < -1e-9)) kept.Add(p + (q - p) * (dp / (dp - dq)));
            }
            polygon = kept;
        }
        return polygon;
    }



    // numbers for the numbered faces, in turn: each with the face most opposite it (if one's really opposite) getting
    // sides + 1 minus it, like real dice; the rest just in turn. 0 for faces without one
    private static int[] Labels(List<(bool Numbered, V3 Normal)> faces, int sides)
    {
        var labels = new int[faces.Count];
        var (low, high) = (1, sides);
        for (var i = 0; i < faces.Count; i++)
        {
            if (!faces[i].Numbered || labels[i] != 0) continue;

            var opposite = -1;
            var best = -0.95;
            for (var j = 0; j < faces.Count; j++)
            {
                if (j == i || !faces[j].Numbered || labels[j] != 0) continue;
                var dot = faces[i].Normal.Dot(faces[j].Normal);
                if (dot < best) (best, opposite) = (dot, j);
            }

            labels[i] = low++;
            if (opposite >= 0) labels[opposite] = high--;
        }
        return labels;
    }



    private static DieFace Face(int[] corners, int label, V3 normal, List<V3> vertices)
    {
        var points = corners.Select(c => vertices[c]).ToList();
        var center = points.Aggregate(new V3(0, 0, 0), (sum, p) => sum + p) * (1.0 / points.Count);

        // the nearest edge sets how big a number fits
        var size = double.MaxValue;
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            var edge = (points[(i + 1) % points.Count] - p).Normalized;
            var toCenter = center - p;
            size = Math.Min(size, (toCenter - edge * toCenter.Dot(edge)).Length);
        }

        return new DieFace(corners, label, center, normal, UpOf(points, center, normal), size);
    }



    // which way a face's number points: a square's (a cube's, a prism's sides) at the middle of an edge, the one facing
    // the die's top if there's one; anything else at its farthest corner (a triangle's or a kite's point, like real dice)
    private static V3 UpOf(List<V3> points, V3 center, V3 normal)
    {
        V3 Flat(V3 v) => (v - normal * v.Dot(normal)).Normalized;

        if (points.Count == 4 && Enumerable.Range(0, 4).All(i => Math.Abs((points[(i + 1) % 4] - points[i]).Normalized.Dot((points[(i + 2) % 4] - points[(i + 1) % 4]).Normalized)) < 0.01))
        {
            var top = Math.Abs(normal.Z) > 0.9 ? new V3(0, -1, 0) : new V3(0, 0, 1);
            return Enumerable.Range(0, 4).Select(i => Flat((points[i] + points[(i + 1) % 4]) * 0.5 - center)).MaxBy(d => d.Dot(top));
        }

        return Flat(points.MaxBy(p => (p - center).Length) - center);
    }



    private static double Get(V3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;
}



// how a die's numbers are written (the preview and the page the same): 6 and 9 get a dot on dice that have both, so
// they can't be mixed up; longer numbers are smaller to fit their face (a negative die's sign makes it a bit smaller);
// dice with more sides than BigAbove have small faces, so once they land their number is drawn big on them too; dice
// with more than NumberedUpTo have no numbers on their faces at all (only the big one)
public static class DiceNumbers
{
    public const int BigAbove = 20;
    public const int NumberedUpTo = 20; // more would be a lot of small numbers to draw (100d100 lagged)



    // whether a landed die's number is drawn big on it: one whose number is underneath (a d4's), a many-sided one's
    // (small faces)
    public static bool IsBig(bool underneath, int sides) => underneath || sides > BigAbove;





    // how many sides a die's shape has: a decimal die's rounded up (d5.5 is a d6), a negative one's as many (d-6 is a d6)
    public static int ShapeOf(double sides) => (int)Math.Ceiling(Math.Abs(sides) - 1e-9);



    // a number as it's written: to places decimal places exactly (3.20), or with none: as few as it needs (3, -5.5)
    public static string Format(double value, int places = -1) => places >= 0
        ? value.ToString("F" + places, System.Globalization.CultureInfo.InvariantCulture)
        : Math.Round(value, StreamAssist.Scripting.Die.MaxPlaces).ToString("0." + new string('#', StreamAssist.Scripting.Die.MaxPlaces), System.Globalization.CultureInfo.InvariantCulture);



    // a complex number as it's written: "3.2 + 1.5i", "4 - 2i" (each part to its places, like Format)
    public static string Complex(double real, double imaginary, int realPlaces = -1, int imaginaryPlaces = -1) =>
        $"{Format(real, realPlaces)} {(imaginary < 0 ? "-" : "+")} {Format(Math.Abs(imaginary), imaginaryPlaces)}i";



    public static string Text(int label, int sides) => sides >= 9 && label is 6 or 9 ? $"{label}." : label.ToString(System.Globalization.CultureInfo.InvariantCulture);



    // the text's font size as a share of its face's size (its inradius)
    public static double SizeFor(string text) => text.TrimStart('-').TrimEnd('.').Length switch
    {
        1 => 1.25,
        2 => 0.95,
        _ => 0.7,
    } * (text.StartsWith('-') ? 0.8 : 1);
}
