using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Jitter2;
using Jitter2.Collision;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;

namespace StreamAssist.Components.Widgets.Model;



// one die as the physics leaves it: where it was every DicePhysics.SampleSeconds (x, y on the board, z above the
// table, in die radii) and how it was turned, and the face it landed on (Top: facing the viewer; otherwise facing the
// table, like a d4's, whose top is a point). Toward: the face it's tipped towards (one thrown to balance on an edge). A
// cut one's Face is the one that shows most
public sealed record SimulatedDie(DieShape Shape, V3[] Positions, Quat[] Turns, DieFace Face, bool Top, DieFace? Toward = null, DieBody? Body = null);



// a die lying still from before, that others thrown later hit: its shape and body (null: its shape itself), where its own
// middle is and how it's turned (in die radii), and whether it's a negative one (only they hit it)
public sealed record LyingDie(DieShape Shape, DieBody? Body, V3 At, Quat Turn, bool Negative);



// a roll worked out as real dice (Jitter2, a rigid-body physics library): thrown in hard from one edge of the board,
// falling, bouncing off the table, the board's edges and each other, tipping over their edges (or nearly, and falling
// back) until they're all still. In die radii (each die fits in a radius of 1) and its own seconds: DiceMotion speeds
// it up or slows it down to the roll's time. The faces they land on are the physics'; DiceMotion swaps numbers so each
// shows the one picked fairly
public static class DicePhysics
{
    // private

    private const float Gravity = 300;
    private const float StepSeconds = 1f / 240;
    private const double MaxSeconds = 10;
    private const double StillSeconds = 0.15;   // all this still: they've stopped
    private const int MaxTries = 8;
    private const double MaxTrySeconds = 3;     // retrying stops after this long (the roll waits for it)
    private const double Flat = 0.97;           // how square to the table a face must be to count as landed on
    private const double Balanced = 0.9995;     // the same for one standing on an edge (2 degrees): leaning on a wall shows
    private const int RoundAbove = 24;          // dice with more sides are nearly balls: they roll a long way
    private const float RollingDrag = 1.5f;     // so on the table they slow by this much a second (a felt table's drag)
    private const float WallThickness = 20;     // die radii
    private const double EntrySpeed = 2;        // a die not on the board yet heads in at least this many board sizes (its short side) a second

    private static readonly Dictionary<int, ConvexHullShape> Hulls = new();



    // public

    public const double SampleSeconds = StepSeconds;
    public const float ComplexRadius = 1.3f;  // a complex die is a ball this big (in die radii) to the physics: about as far as its drawing reaches



    // public api

    // the dice (their sides) thrown on a board width by height die radii, and when one hit something hard enough to
    // hear. Tried again (a few times) when a die ends up leaning (on another die), on a face without a number (a
    // coin's rim) or off the board; past that the roll is kept, each such die counting its most upward numbered face.
    // Negative dice (negative: true for those) and the rest pass straight through each other: each kind only hits its own
    // kind (and the walls). A d0 (just a 0, nothing solid) passes through every die and only hits the walls. Complex
    // dice (complex: true for those) are balls that only hit each other and the walls (their tumble through 4D is
    // drawn, not simulated). thrownAs: what's thrown in place of each die (a balancing one's, a cut one's); null: itself. lying: dice already on the
    // board, which don't move
    public static (SimulatedDie[] Dice, double Seconds, List<double> Hits) Simulate(IReadOnlyList<int> sides, double width, double height, Random random,
        IReadOnlyList<bool>? negative = null, IReadOnlyList<bool>? complex = null, IReadOnlyList<DieBody?>? thrownAs = null, IReadOnlyList<LyingDie>? lying = null) =>
        Simulate([.. sides.Select(DieShape.For)], width, height, random, negative, complex, thrownAs, lying);



    // the same for dice by their shapes (a part strip has its own)
    public static (SimulatedDie[] Dice, double Seconds, List<double> Hits) Simulate(IReadOnlyList<DieShape> shapes, double width, double height, Random random,
        IReadOnlyList<bool>? negative = null, IReadOnlyList<bool>? complex = null, IReadOnlyList<DieBody?>? thrownAs = null, IReadOnlyList<LyingDie>? lying = null)
    {
        var balls = complex ?? [.. shapes.Select(_ => false)];
        var kinds = shapes.Select((_, i) => balls[i] ? 2 : negative?[i] == true ? 1 : 0).ToList();
        var stands = thrownAs ?? [.. shapes.Select(_ => (DieBody?)null)];
        var clock = Stopwatch.StartNew();
        for (var attempt = 1; ; attempt++)
        {
            var last = attempt >= MaxTries || clock.Elapsed.TotalSeconds > MaxTrySeconds;
            if (Once(shapes, kinds, stands, lying ?? [], width, height, random, last) is { } done)
                return done;
        }
    }



    // simulating

    // one throw; null if it has to be thrown again (never when it's the last)
    // kinds: 0 a die, 1 a negative die, 2 a complex die (a ball); each only hits its own kind
    private static (SimulatedDie[], double, List<double>)? Once(IReadOnlyList<DieShape> shapes, IReadOnlyList<int> kinds, IReadOnlyList<DieBody?> stands, IReadOnlyList<LyingDie> lying, double width, double height, Random random, bool last)
    {
        using var world = new World();
        world.Gravity = new JVector(0, 0, -Gravity);
        world.SubstepCount = 2;
        world.AllowDeactivation = false;
        world.SolveMode = SolveMode.Deterministic; // the same throw always rolls the same (the tests rely on it)

        // the table and the board's edges (tall, so nothing goes over them, and thick, so a pile of dice can't push one
        // through)
        var (w, h) = ((float)width, (float)height);
        Static(world, new BoxShape(w + 200, h + 200, 2), new JVector(w / 2, h / 2, -1), 0.45f, 0.4f);
        var walls = new[]
        {
            Static(world, new BoxShape(WallThickness, h + 200, 200), new JVector(-WallThickness / 2, h / 2, 100), 0.7f, 0.2f),
            Static(world, new BoxShape(WallThickness, h + 200, 200), new JVector(w + WallThickness / 2, h / 2, 100), 0.7f, 0.2f),
            Static(world, new BoxShape(w + 200, WallThickness, 200), new JVector(w / 2, -WallThickness / 2, 100), 0.7f, 0.2f),
            Static(world, new BoxShape(w + 200, WallThickness, 200), new JVector(w / 2, h + WallThickness / 2, 100), 0.7f, 0.2f),
        };

        // thrown from one edge: in rows along it (more rows further out when they don't fit in one), just outside it,
        // flying in and up at about the same angle, hard enough to cross the board and more, spinning
        var edge = random.Next(4);
        var (along, across) = edge < 2 ? (height, width) : (width, height);
        var perRow = Math.Max(1, (int)((along - 1) / 2.2));
        var rows = (shapes.Count + perRow - 1) / perRow;
        var heading = (random.NextDouble() - 0.5) * 1.2;
        var middle = along * (0.3 + random.NextDouble() * 0.4);
        var bodies = new RigidBody[shapes.Count];
        var aims = new JVector[shapes.Count]; // where each heads for until it's on the board
        for (var i = 0; i < shapes.Count; i++)
        {
            var (row, column) = (i / perRow, i % perRow);
            var inRow = Math.Min(perRow, shapes.Count - row * perRow);
            var at = middle + (column - (inRow - 1) / 2.0) * 2.2 + (random.NextDouble() - 0.5) * 0.4;
            at = along > 2.4 ? Math.Clamp(at, 1.2, along - 1.2) : along / 2;
            var depth = -1.3 - row * 2.2 - random.NextDouble() * 0.3;
            var speed = across * (3.3 + random.NextDouble() * 1.4);
            var turn = heading + (random.NextDouble() - 0.5) * 0.3;
            var (inward, sideways) = (Math.Cos(turn) * speed, Math.Sin(turn) * speed);
            var (x, y, vx, vy) = edge switch
            {
                0 => (depth, at, inward, sideways),
                1 => (width - depth, at, -inward, sideways),
                2 => (at, depth, sideways, inward),
                _ => (at, height - depth, sideways, -inward),
            };

            var reach = -depth + across / 2; // the way it's thrown, about half way across
            aims[i] = new JVector((float)Math.Clamp(x + vx / speed * reach, 1.5, width - 1.5), (float)Math.Clamp(y + vy / speed * reach, 1.5, height - 1.5), 0);

            var body = world.CreateRigidBody();
            body.AddShape(kinds[i] == 2 ? new SphereShape(ComplexRadius) : ShapeOf(shapes[i], stands[i]));
            body.Position = new JVector((float)x, (float)y, (float)(2 + random.NextDouble() * 2 + row * 0.5));
            body.Orientation = RandomTurn(random);
            body.Velocity = new JVector((float)vx, (float)vy, (float)(5 + random.NextDouble() * 10));
            body.AngularVelocity = RandomDirection(random) * (float)(15 + random.NextDouble() * 20);
            body.Restitution = 0.55f;
            body.Friction = 0.4f;
            body.Damping = (0.0005f, 0.002f);
            body.Tag = i;
            if (shapes[i].Glyph != null && kinds[i] != 2) // a d0's puck: flat, only spinning
            {
                body.Orientation = Yaw(random.NextDouble() * Math.Tau);
                body.AngularVelocity = new JVector(0, 0, (float)((random.Next(2) * 2 - 1) * (10 + random.NextDouble() * 15)));
            }
            bodies[i] = body;
        }

        // the ones already there (after the thrown ones in the filter's lists)
        for (var i = 0; i < lying.Count; i++)
        {
            var (die, turn) = (lying[i], lying[i].Turn);
            var centre = die.Body is { } own ? die.At + turn.ToMat3().Apply(own.Centre) : die.At;
            var body = Static(world, ShapeOf(die.Shape, die.Body), J(centre), 0.55f, 0.4f);
            body.Orientation = new JQuaternion((float)turn.X, (float)turn.Y, (float)turn.Z, (float)turn.W);
            body.Tag = bodies.Length + i;
        }

        // a die goes through the board's edges until it's on the board
        var entered = new bool[bodies.Length + lying.Count];
        Array.Fill(entered, true, bodies.Length, lying.Count);
        world.NarrowPhaseFilter = new EdgeFilter(walls, entered, [.. kinds, .. lying.Select(l => l.Negative ? 1 : 0)],
            [.. shapes.Select((n, i) => kinds[i] != 2 && n.Glyph != null), .. lying.Select(_ => false)]);
        var minimum = (float)(Math.Min(width, height) * EntrySpeed); // how fast one still outside always heads in

        var positions = bodies.Select(_ => new List<V3>()).ToArray();
        var turns = bodies.Select(_ => new List<Quat>()).ToArray();
        var hits = new List<double>();
        var lastHit = new double[bodies.Length];
        var velocities = bodies.Select(b => b.Velocity).ToArray();
        var still = 0.0;
        var seconds = 0.0;
        for (; ; seconds += StepSeconds)
        {
            for (var i = 0; i < bodies.Length; i++)
            {
                var p = bodies[i].Position;
                var q = bodies[i].Orientation;
                var turn = new Quat(q.W, q.X, q.Y, q.Z);
                var at = new V3(p.X, p.Y, p.Z);
                positions[i].Add(stands[i] is { } part ? at - turn.ToMat3().Apply(part.Centre) : at); // the die's own middle, not its weight's
                turns[i].Add(turn);
                entered[i] |= p.X > 1 && p.X < w - 1 && p.Y > 1 && p.Y < h - 1;
            }
            if (still >= StillSeconds || seconds >= MaxSeconds)
                break;
            world.Step(StepSeconds, false);

            // off the board: one still on its way in is steered at the board (back rows of a big throw start far out, and
            // without this some land short and never get there); one that got out after it was in is put back, bouncing
            for (var i = 0; i < bodies.Length; i++)
            {
                var p = bodies[i].Position;
                var v = bodies[i].Velocity;
                if (!entered[i])
                {
                    var to = aims[i] - new JVector(p.X, p.Y, 0);
                    var toward = to * (1 / Math.Max(1e-3f, to.Length()));
                    var speed = v.X * toward.X + v.Y * toward.Y;
                    if (speed < minimum) bodies[i].Velocity = v + toward * (minimum - speed);
                    continue;
                }
                if (p.X > 0 && p.X < w && p.Y > 0 && p.Y < h) continue;
                bodies[i].Position = new JVector(Math.Clamp(p.X, 1, w - 1), Math.Clamp(p.Y, 1, h - 1), p.Z);
                bodies[i].Velocity = new JVector(p.X <= 0 || p.X >= w ? -v.X : v.X, p.Y <= 0 || p.Y >= h ? -v.Y : v.Y, v.Z);
            }

            // a d0's puck stays flat: only its spin on the table is kept (it slides and bounces, it never tumbles)
            for (var i = 0; i < bodies.Length; i++)
            {
                if (shapes[i].Glyph == null || kinds[i] == 2) continue;
                var q = bodies[i].Orientation;
                var (ax, ay) = (1 - 2 * (q.Y * q.Y + q.Z * q.Z), 2 * (q.X * q.Y + q.W * q.Z)); // where its x axis points
                bodies[i].Orientation = Yaw(Math.Atan2(ay, ax));
                bodies[i].AngularVelocity = new JVector(0, 0, bodies[i].AngularVelocity.Z);
            }

            // round dice (and complex dice' balls) on the table slow down (their faces are too small to stop them)
            for (var i = 0; i < bodies.Length; i++)
            {
                if ((shapes[i].Sides <= RoundAbove && kinds[i] != 2) || bodies[i].Position.Z > 1.15) continue;
                var keep = 1 - RollingDrag * StepSeconds;
                var v = bodies[i].Velocity;
                bodies[i].Velocity = new JVector(v.X * keep, v.Y * keep, v.Z);
                bodies[i].AngularVelocity *= keep;
            }

            // a hit: a sudden change of speed (other than falling), at most one a die every 60 ms
            var allStill = true;
            for (var i = 0; i < bodies.Length; i++)
            {
                var v = bodies[i].Velocity;
                var change = v - velocities[i];
                change.Z += Gravity * StepSeconds;
                if (change.Length() > 8 && seconds - lastHit[i] > 0.06)
                {
                    hits.Add(seconds);
                    lastHit[i] = seconds;
                }
                velocities[i] = v;
                if (v.Length() > 0.3 || bodies[i].AngularVelocity.Length() > 0.3)
                    allStill = false;
            }
            still = allStill ? still + StepSeconds : 0;
        }

        // the face each landed on: facing up, or (a d4, a prism on its side) facing down; leaning, on a face without a
        // number or off the board isn't a landing
        var dice = new SimulatedDie[bodies.Length];
        for (var i = 0; i < bodies.Length; i++)
        {
            var shape = shapes[i];
            var end = positions[i][^1];
            var onBoard = end.X > 0 && end.X < width && end.Y > 0 && end.Y < height;
            if (shape.LandsAnyway || kinds[i] == 2) // a d0's 0, a d1's strip, a complex die's ball: lands however it lands (it's the same number whichever way up)
            {
                if (!onBoard && !last) return null;
                dice[i] = new SimulatedDie(shape, [.. positions[i]], [.. turns[i]], shape.Faces.FirstOrDefault(f => f.Label > 0) ?? shape.Faces[0], true);
                continue;
            }

            var turn = turns[i][^1].ToMat3();
            if (stands[i] is { } stand)
            {
                var above = stand.Landings.MaxBy(l => turn.Apply(l.Normal).Z)!;
                var below = stand.Landings.MinBy(l => turn.Apply(l.Normal).Z)!;
                var flat = turn.Apply(below.Normal).Z < -Flat;
                if (stand.Cut != null) // lying on any side of it will do
                {
                    if ((!flat || !onBoard) && !last) return null;
                    dice[i] = new SimulatedDie(shape, [.. positions[i]], [.. turns[i]], DieBody.Seen(shape, stand.Cut, turn)[0].Face, true, null, stand);
                    continue;
                }
                var (landing, onTop) = turn.Apply(below.Normal).Z > -Balanced ? (null, true)
                    : turn.Apply(above.Normal).Z > Flat && above.Face != null ? (above, true) : below.Face != null ? (below, false) : (null, true);
                if ((landing == null || !onBoard) && !last) return null;
                landing ??= stand.Landings.Where(l => l.Face != null).MaxBy(l => turn.Apply(l.Normal).Z)!;
                dice[i] = new SimulatedDie(shape, [.. positions[i]], [.. turns[i]], landing.Face!, onTop, landing.Toward, stand);
                continue;
            }
            var up = shape.Faces.MaxBy(f => turn.Apply(f.Normal).Z)!;
            var down = shape.Faces.MinBy(f => turn.Apply(f.Normal).Z)!;
            var (face, top) = turn.Apply(up.Normal).Z > Flat && up.Label > 0 ? (up, true)
                : turn.Apply(down.Normal).Z < -Flat && down.Label > 0 ? (down, false)
                : (null, true);
            if ((face == null || !onBoard) && !last)
                return null;
            face ??= shape.Faces.Where(f => f.Label > 0).MaxBy(f => turn.Apply(f.Normal).Z)!;
            dice[i] = new SimulatedDie(shape, [.. positions[i]], [.. turns[i]], face, top);
        }
        return (dice, seconds, hits);
    }



    // helpers



    private static RigidBody Static(World world, RigidBodyShape shape, JVector position, float restitution, float friction)
    {
        var body = world.CreateRigidBody();
        body.AddShape(shape);
        body.Position = position;
        body.MotionType = MotionType.Static;
        body.Restitution = restitution;
        body.Friction = friction;
        return body;
    }



    private static RigidBodyShape ShapeOf(DieShape shape, DieBody? body) => body != null ? new PointCloudShape(body.Points.Select(J).ToList())
        : shape.LandsAnyway ? CloudOf(shape) : HullOf(shape).Clone();



    // a die's shape for the physics, from its faces (made once per number of sides; each body gets a copy). Only
    // convex dice come here, one shape per number of sides
    private static ConvexHullShape HullOf(DieShape shape)
    {
        lock (Hulls)
        {
            if (Hulls.TryGetValue(shape.Sides, out var hull))
                return hull;

            var triangles = new List<JTriangle>();
            foreach (var face in shape.Faces)
                for (var i = 1; i + 1 < face.Corners.Length; i++)
                    triangles.Add(new JTriangle(J(shape.Vertices[face.Corners[0]]), J(shape.Vertices[face.Corners[i]]), J(shape.Vertices[face.Corners[i + 1]])));
            return Hulls[shape.Sides] = new ConvexHullShape(triangles);
        }
    }



    // a die with no faces to land on (a d0's puck, a d1's strip) for the physics: it collides as the space its points
    // wrap (a strip's hole and twist don't catch anything)
    private static PointCloudShape CloudOf(DieShape shape) => new(shape.Vertices.Select(J).ToList());



    // turned only about the table's up, by angle (radians)
    private static JQuaternion Yaw(double angle) => new(0, 0, (float)Math.Sin(angle / 2), (float)Math.Cos(angle / 2));



    private static JVector J(V3 v) => new((float)v.X, (float)v.Y, (float)v.Z);



    private static JVector RandomDirection(Random random)
    {
        var z = random.NextDouble() * 2 - 1;
        var angle = random.NextDouble() * Math.Tau;
        var r = Math.Sqrt(1 - z * z);
        return new JVector((float)(r * Math.Cos(angle)), (float)(r * Math.Sin(angle)), (float)z);
    }



    // any turn, every one as likely (Shoemake's method)
    private static JQuaternion RandomTurn(Random random)
    {
        var (u1, u2, u3) = (random.NextDouble(), random.NextDouble() * Math.Tau, random.NextDouble() * Math.Tau);
        var (a, b) = (Math.Sqrt(1 - u1), Math.Sqrt(u1));
        return new JQuaternion((float)(a * Math.Sin(u2)), (float)(a * Math.Cos(u2)), (float)(b * Math.Sin(u3)), (float)(b * Math.Cos(u3)));
    }



    // lets a die through the board's edges until it's entered the board, dice of different kinds (a die, a negative
    // die, a complex die) through each other, and a d0 (ghost) through every die
    private sealed class EdgeFilter(RigidBody[] edges, bool[] entered, IReadOnlyList<int> kinds, bool[] ghost) : INarrowPhaseFilter
    {
        public bool Filter(RigidBodyShape shapeA, RigidBodyShape shapeB, ref JVector pointA, ref JVector pointB, ref JVector normal, ref float penetration)
        {
            var (a, b) = (shapeA.RigidBody, shapeB.RigidBody);
            if (Array.IndexOf(edges, a) >= 0 && b.Tag is int i) return entered[i];
            if (Array.IndexOf(edges, b) >= 0 && a.Tag is int j) return entered[j];
            if (a.Tag is int da && b.Tag is int db) // two still on their way in pass through each other (they'd pile up outside)
                return kinds[da] == kinds[db] && !ghost[da] && !ghost[db] && (entered[da] || entered[db]);
            return true;
        }
    }
}
