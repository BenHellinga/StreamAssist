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
// table, like a d4's, whose top is a point)
public sealed record SimulatedDie(DieShape Shape, V3[] Positions, Quat[] Turns, DieFace Face, bool Top);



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
    private const int RoundAbove = 24;          // dice with more sides are nearly balls: they roll a long way
    private const float RollingDrag = 1.5f;     // so on the table they slow by this much a second (a felt table's drag)

    private static readonly Dictionary<int, ConvexHullShape> Hulls = new();



    // public

    public const double SampleSeconds = StepSeconds;



    // public api

    // the dice (their sides) thrown on a board width by height die radii, and when one hit something hard enough to
    // hear. Tried again (a few times) when a die ends up leaning (on another die), on a face without a number (a
    // coin's rim) or off the board; past that the roll is kept, each such die counting its most upward numbered face
    public static (SimulatedDie[] Dice, double Seconds, List<double> Hits) Simulate(IReadOnlyList<int> sides, double width, double height, Random random)
    {
        var clock = Stopwatch.StartNew();
        for (var attempt = 1; ; attempt++)
        {
            var last = attempt >= MaxTries || clock.Elapsed.TotalSeconds > MaxTrySeconds;
            if (Once(sides, width, height, random, last) is { } done)
                return done;
        }
    }



    // simulating

    // one throw; null if it has to be thrown again (never when it's the last)
    private static (SimulatedDie[], double, List<double>)? Once(IReadOnlyList<int> sides, double width, double height, Random random, bool last)
    {
        using var world = new World();
        world.Gravity = new JVector(0, 0, -Gravity);
        world.SubstepCount = 2;
        world.AllowDeactivation = false;
        world.SolveMode = SolveMode.Deterministic; // the same throw always rolls the same (the tests rely on it)

        // the table and the board's edges (tall, so nothing goes over them)
        var (w, h) = ((float)width, (float)height);
        Static(world, new BoxShape(w + 200, h + 200, 2), new JVector(w / 2, h / 2, -1), 0.45f, 0.4f);
        var walls = new[]
        {
            Static(world, new BoxShape(2, h + 200, 200), new JVector(-1, h / 2, 100), 0.7f, 0.2f),
            Static(world, new BoxShape(2, h + 200, 200), new JVector(w + 1, h / 2, 100), 0.7f, 0.2f),
            Static(world, new BoxShape(w + 200, 2, 200), new JVector(w / 2, -1, 100), 0.7f, 0.2f),
            Static(world, new BoxShape(w + 200, 2, 200), new JVector(w / 2, h + 1, 100), 0.7f, 0.2f),
        };

        // thrown from one edge: in rows along it (more rows further out when they don't fit in one), just outside it,
        // flying in and up at about the same angle, hard enough to cross the board and more, spinning
        var edge = random.Next(4);
        var (along, across) = edge < 2 ? (height, width) : (width, height);
        var perRow = Math.Max(1, (int)((along - 1) / 2.2));
        var rows = (sides.Count + perRow - 1) / perRow;
        var heading = (random.NextDouble() - 0.5) * 1.2;
        var middle = along * (0.3 + random.NextDouble() * 0.4);
        var bodies = new RigidBody[sides.Count];
        for (var i = 0; i < sides.Count; i++)
        {
            var (row, column) = (i / perRow, i % perRow);
            var inRow = Math.Min(perRow, sides.Count - row * perRow);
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

            var body = world.CreateRigidBody();
            body.AddShape(sides[i] == 1 ? StripOf() : HullOf(sides[i]).Clone());
            body.Position = new JVector((float)x, (float)y, (float)(2 + random.NextDouble() * 2 + row * 0.5));
            body.Orientation = RandomTurn(random);
            body.Velocity = new JVector((float)vx, (float)vy, (float)(5 + random.NextDouble() * 10));
            body.AngularVelocity = RandomDirection(random) * (float)(15 + random.NextDouble() * 20);
            body.Restitution = 0.55f;
            body.Friction = 0.4f;
            body.Damping = (0.0005f, 0.002f);
            body.Tag = i;
            bodies[i] = body;
        }

        // a die goes through the board's edges until it's on the board
        var entered = new bool[bodies.Length];
        world.NarrowPhaseFilter = new EdgeFilter(walls, entered);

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
                positions[i].Add(new V3(p.X, p.Y, p.Z));
                turns[i].Add(new Quat(q.W, q.X, q.Y, q.Z));
                entered[i] |= p.X > 1 && p.X < w - 1 && p.Y > 1 && p.Y < h - 1;
            }
            if (still >= StillSeconds || seconds >= MaxSeconds)
                break;
            world.Step(StepSeconds, false);

            // round dice on the table slow down (their faces are too small to stop them)
            for (var i = 0; i < bodies.Length; i++)
            {
                if (sides[i] <= RoundAbove || bodies[i].Position.Z > 1.15) continue;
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
            var shape = DieShape.For(sides[i]);
            var end = positions[i][^1];
            var onBoard = end.X > 0 && end.X < width && end.Y > 0 && end.Y < height;
            if (shape.IsSurface) // a d1's strip lands however it lands: it's a 1 whichever way up
            {
                if (!onBoard && !last) return null;
                dice[i] = new SimulatedDie(shape, [.. positions[i]], [.. turns[i]], shape.FaceOf(1), true);
                continue;
            }

            var turn = turns[i][^1].ToMat3();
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



    // a die's shape for the physics, from its faces (made once per number of sides; each body gets a copy)
    private static ConvexHullShape HullOf(int sides)
    {
        lock (Hulls)
        {
            if (Hulls.TryGetValue(sides, out var hull))
                return hull;

            var shape = DieShape.For(sides);
            var triangles = new List<JTriangle>();
            foreach (var face in shape.Faces)
                for (var i = 1; i + 1 < face.Corners.Length; i++)
                    triangles.Add(new JTriangle(J(shape.Vertices[face.Corners[0]]), J(shape.Vertices[face.Corners[i]]), J(shape.Vertices[face.Corners[i + 1]])));
            return Hulls[sides] = new ConvexHullShape(triangles);
        }
    }



    // a d1's strip for the physics: it collides as the space its points wrap (its hole and twist don't catch anything)
    private static PointCloudShape StripOf() => new(DieShape.For(1).Vertices.Select(J).ToList());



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



    // lets a die through the board's edges until it's entered the board
    private sealed class EdgeFilter(RigidBody[] edges, bool[] entered) : INarrowPhaseFilter
    {
        public bool Filter(RigidBodyShape shapeA, RigidBodyShape shapeB, ref JVector pointA, ref JVector pointB, ref JVector normal, ref float penetration)
        {
            var (a, b) = (shapeA.RigidBody, shapeB.RigidBody);
            if (Array.IndexOf(edges, a) >= 0 && b.Tag is int i) return entered[i];
            if (Array.IndexOf(edges, b) >= 0 && a.Tag is int j) return entered[j];
            return true;
        }
    }
}
