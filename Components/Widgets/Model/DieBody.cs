using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamAssist.Components.Widgets.Model;



// what the physics throws in place of a die that isn't just its own shape (DicePhysics; the die drawn is still the die):
// its corners, round its centre of mass (Centre, in the die's own space), and every way it can come to rest
public sealed record DieBody(V3[] Points, V3 Centre, IReadOnlyList<DieLanding> Landings, DieCut? Cut = null)
{
    // private

    private const double MinPortion = 0.1;  // a smaller part is this big to the physics (a sliver falls through things)
    private const double EndDistance = 1.2; // how far out a balancing die's sides without a number are (a coin's two, a d3's ends), in die radii: too tall to stand on



    // public api

    // a die that can only come to rest balanced between two neighbouring faces, share of the way from one to the other
    // (0.2: tipped a fifth of the way over): the space inside one plane for each such way to balance. A plane tipped part
    // way between two faces touches the die along exactly the edge they share, so lying on it is the die standing on that
    // edge, with nothing holding it there (a cube's, half way, is a rhombic dodecahedron with the cube's edges across its
    // faces)
    public static DieBody Balancing(DieShape shape, double share)
    {
        var planes = new List<(V3 Normal, double Distance, bool Numbered)>();
        var landings = new List<DieLanding>();
        void End(V3 normal)
        {
            planes.Add((normal, EndDistance, false));
            landings.Add(new DieLanding(normal, null, null));
        }
        void Add(V3 normal, DieFace face, DieFace toward)
        {
            planes.Add((normal, shape.Vertices.Max(v => v.Dot(normal)), true));
            landings.Add(new DieLanding(normal, face, toward));
        }

        var half = Math.Abs(share - 0.5) < 1e-9; // half way is the same plane from either side
        if (shape.Sides == 2)
        {
            // a coin leans over its rim, any way round
            const int around = 24;
            foreach (var (face, toward) in new[] { (shape.FaceOf(1), shape.FaceOf(2)), (shape.FaceOf(2), shape.FaceOf(1)) })
                for (var k = 0; k < around; k++)
                {
                    if (half && (k % 2 == 0) == (face.Label == 1)) continue; // each side every other one
                    var outward = new V3(Math.Cos(Math.Tau * k / around), Math.Sin(Math.Tau * k / around), 0);
                    Add(face.Normal * Math.Cos(share * Math.PI) + outward * Math.Sin(share * Math.PI), face, toward);
                }
            foreach (var label in new[] { 1, 2 }) End(shape.FaceOf(label).Normal); // or it'd go on forever standing up
        }
        else
        {
            var edges = new Dictionary<(int, int), DieFace>(); // each edge's face, its corners in that face's order
            foreach (var face in shape.Faces)
                for (var i = 0; i < face.Corners.Length; i++)
                    edges[(face.Corners[i], face.Corners[(i + 1) % face.Corners.Length])] = face;
            foreach (var ((a, b), face) in edges)
            {
                if (face.Label == 0 || !edges.TryGetValue((b, a), out var toward) || toward.Label == 0 || (half && a > b)) continue;
                var angle = Math.Acos(Math.Clamp(face.Normal.Dot(toward.Normal), -1, 1));
                Add((face.Normal * Math.Sin((1 - share) * angle) + toward.Normal * Math.Sin(share * angle)).Normalized, face, toward);
            }
            foreach (var face in shape.Faces.Where(f => f.Label == 0)) End(face.Normal);
        }

        var points = Enumerable.Range(0, planes.Count).SelectMany(i => DieShape.FacePolygon(planes, i));
        return new DieBody(Apart(points), new V3(0, 0, 0), landings);
    }



    // what's left of a cut die, its weight where that part's is: it can rest on any of its faces or on the cut
    public static DieBody Part(DieShape shape, DieCut cut, double portion)
    {
        var solid = Math.Abs(portion) >= MinPortion ? cut : DieCut.For(shape, cut.Normal, MinPortion)!;
        var (faces, cap, _) = solid.Apply(shape);
        var centre = solid.CentreOf(shape);
        return new DieBody([.. Apart(faces.SelectMany(f => f.Points).Concat(cap)).Select(p => p - centre)], centre,
            [.. faces.Select(f => new DieLanding(f.Face.Normal, f.Face, null)), new DieLanding(solid.Normal * -1, null, null)], cut);
    }



    // the numbered faces of a cut die that show from above, turned that way, and how much each does (its area left, as
    // foreshortened; they add up to 1), most first. With nothing but the cut showing (under 2% of what's seen is
    // numbered): the one it's lying on, like a d4's. One pass over its faces, however many
    public static IReadOnlyList<(DieFace Face, double Weight)> Seen(DieShape shape, DieCut cut, Mat3 turn)
    {
        var (faces, cap, _) = cut.Apply(shape);
        var seen = faces.Select(f => (f.Face, Area: Area(f.Points) * turn.Apply(f.Face.Normal).Z)).Where(f => f.Area > 0).ToList();
        var numbered = seen.Where(f => f.Face.Label > 0).OrderByDescending(f => f.Area).ToList();
        var total = numbered.Sum(f => f.Area);
        if (total > 0.02 * (seen.Sum(f => f.Area) + Area(cap) * Math.Max(0, turn.Apply(cut.Normal * -1).Z)))
            return [.. numbered.Select(f => (f.Face, f.Area / total))];
        return [(faces.Select(f => f.Face).Where(f => f.Label > 0).DefaultIfEmpty(shape.Faces.First(f => f.Label > 0)).MinBy(f => turn.Apply(f.Normal).Z)!, 1)];
    }



    // helpers

    private static double Area(V3[] points)
    {
        if (points.Length < 3) return 0;
        var sum = new V3(0, 0, 0);
        for (var i = 1; i + 1 < points.Length; i++) sum += (points[i] - points[0]).Cross(points[i + 1] - points[0]);
        return sum.Length / 2;
    }



    // the points, each once (neighbouring faces share their corners)
    private static V3[] Apart(IEnumerable<V3> points) => [.. points.DistinctBy(p => (Math.Round(p.X, 5), Math.Round(p.Y, 5), Math.Round(p.Z, 5)))];
}



// one way a DieBody can come to rest: Normal straight down (or up), on (or showing) Face, tipped towards Toward when it's
// balancing between the two. Face null: not a number (a cut, a prism's end)
public sealed record DieLanding(V3 Normal, DieFace? Face, DieFace? Toward);
