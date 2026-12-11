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



// the shape of a die with that many sides, as big as fits in a radius of 1: d0 a coin with a sad face on both sides, d1
// a Möbius strip (one side, so it's always a 1; a surface, not a solid: IsSurface), d2 a coin, d3 a triangular prism, d4, d6,
// d8, d12 and d20 the usual solids, other even dice up to d24 d10-like (trapezohedrons, every face a kite), everything
// else (odd ones, and from d26) a ball of evenly spread faces. Each is the space inside one plane per face, so every
// numbered face is really there. Numbers are paired so opposite faces add up to sides + 1, like real dice
public sealed class DieShape
{
    // private



    private static readonly ConcurrentDictionary<int, DieShape> Shapes = new();
    private readonly Dictionary<int, DieFace> _byLabel;



    // public



    public int Sides { get; }
    public bool IsSurface { get; } // a d1's strip: both sides of each face show, nothing numbered on it
    public IReadOnlyList<V3> Vertices { get; }
    public IReadOnlyList<DieFace> Faces { get; }



    // constructor



    private DieShape(int sides, IReadOnlyList<V3> vertices, IReadOnlyList<DieFace> faces, bool isSurface = false)
    {
        Sides = sides;
        IsSurface = isSurface;
        Vertices = vertices;
        Faces = faces;
        _byLabel = faces.Where(f => f.Label > 0).GroupBy(f => f.Label).ToDictionary(g => g.Key, g => g.First()); // a d0's two: the first
    }



    // public api



    // made once per number of sides, then kept
    public static DieShape For(int sides) => Shapes.GetOrAdd(sides, Build);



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
        var scale = 1 / vertices.Max(v => v.Length);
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
            case 0 or 2: // a coin: two numbered sides, a 24-sided rim
                Add(new(0, 0, 1), 0.22);
                Add(new(0, 0, -1), 0.22);
                for (var k = 0; k < 24; k++) Add(new(Math.Cos(k * Math.PI / 12), Math.Sin(k * Math.PI / 12), 0), 1, false);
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



    // a d1: a Möbius strip, a band with a half twist (so it has only one side), in quads around it (the band is straight
    // across, so one quad spans it). Its faces' normals flip where the band meets itself again, so it's drawn from both
    // sides (IsSurface). A 1 is printed across the band at Ones spots round it, standing across the band, as big as fits
    private static DieShape Mobius()
    {
        const int around = 64, across = 1, ones = 4;
        const double half = 0.45; // half the band's width, its middle circle's radius being 1

        // going all the way round comes back to the start upside down: the last ring is the first one reversed
        int Index(int i, int j) => i == around ? across - j : i * (across + 1) + j;
        var vertices = new List<V3>();
        for (var i = 0; i < around; i++)
            for (var j = 0; j <= across; j++)
            {
                var (u, v) = (Math.Tau * i / around, -half + 2 * half * j / across);
                var ring = 1 + v * Math.Cos(u / 2);
                vertices.Add(new V3(ring * Math.Cos(u), ring * Math.Sin(u), v * Math.Sin(u / 2)));
            }

        var scale = 1 / vertices.Max(v => v.Length);
        var scaled = vertices.Select(v => v * scale).ToList();
        var faces = new List<DieFace>();
        for (var i = 0; i < around; i++)
            for (var j = 0; j < across; j++)
            {
                int[] corners = [Index(i, j), Index(i + 1, j), Index(i + 1, j + 1), Index(i, j + 1)];
                var normal = (scaled[corners[1]] - scaled[corners[0]]).Cross(scaled[corners[3]] - scaled[corners[0]]).Normalized;
                var face = Face(corners, 0, normal, scaled);
                if (i % (around / ones) == 0)
                {
                    var acrossBand = (scaled[corners[3]] - scaled[corners[0]] + scaled[corners[2]] - scaled[corners[1]]) * 0.5;
                    face = face with { Label = 1, Up = acrossBand.Normalized, Size = acrossBand.Length * 0.4 };
                }
                faces.Add(face);
            }
        return new DieShape(1, scaled, faces, isSurface: true);
    }



    // the face a plane makes: a big square on it, cut down by every other plane
    private static List<V3> FacePolygon(List<(V3 Normal, double Distance, bool Numbered)> planes, int index)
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
    // sides + 1 minus it, like real dice; the rest just in turn (a d0's both 1, shown as its sad face). 0 for faces without one
    private static int[] Labels(List<(bool Numbered, V3 Normal)> faces, int sides)
    {
        var labels = new int[faces.Count];
        if (sides == 0) return [.. faces.Select(f => f.Numbered ? 1 : 0)];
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
// they can't be mixed up; longer numbers are smaller to fit their face; dice with more sides than BigAbove have small
// faces, so once they land their number is drawn big on them too
public static class DiceNumbers
{
    public const int BigAbove = 20;



    // whether a landed die's number is drawn big on it: one whose number is underneath (a d4's), a many-sided one's
    // (small faces), a d1's (its strip has no number on it)
    public static bool IsBig(bool underneath, int sides) => underneath || sides == 1 || sides > BigAbove;



    // the number a face shows on a die whose shown and result numbers swap places (a roll lands where the physics put
    // it, then shows the number picked fairly)
    public static int Swapped(int label, int shown, int result) => label == shown ? result : label == result ? shown : label;



    public const string SadFace = "☹"; // a d0's sides (it always rolls 0)



    public static string Text(int label, int sides) => sides == 0 ? SadFace : sides >= 9 && label is 6 or 9 ? $"{label}." : label.ToString(System.Globalization.CultureInfo.InvariantCulture);



    // the text's font size as a share of its face's size (its inradius)
    public static double SizeFor(string text) => text.TrimEnd('.').Length switch
    {
        1 => 1.25,
        2 => 0.95,
        _ => 0.7,
    };
}
