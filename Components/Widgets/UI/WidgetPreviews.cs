using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using StreamAssist.Components.Widgets.Model;

namespace StreamAssist.Components.Widgets.UI;



// a Mic Bounce's preview: its image at the bottom left, risen by its level, scaled so the whole way up fits (the page
// does the same at its own size)
public sealed class BouncePreview : Control
{
    public static readonly StyledProperty<IImage?> SourceProperty = AvaloniaProperty.Register<BouncePreview, IImage?>(nameof(Source));
    public static readonly StyledProperty<double> LevelProperty = AvaloniaProperty.Register<BouncePreview, double>(nameof(Level));
    public static readonly StyledProperty<double> BounceHeightProperty = AvaloniaProperty.Register<BouncePreview, double>(nameof(BounceHeight));

    public IImage? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public double Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public double BounceHeight { get => GetValue(BounceHeightProperty); set => SetValue(BounceHeightProperty, value); }



    static BouncePreview() => AffectsRender<BouncePreview>(SourceProperty, LevelProperty, BounceHeightProperty);



    public override void Render(DrawingContext context)
    {
        if (Source is not { } image) return;

        var size = image.Size;
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (size.Width <= 0 || size.Height <= 0 || w <= 0 || h <= 0) return;

        var scale = Math.Min(w / size.Width, h / (size.Height + BounceHeight));
        var drawn = new Size(size.Width * scale, size.Height * scale);
        var rise = Level * BounceHeight * scale;
        var rect = new Rect(0, h - drawn.Height - rise, drawn.Width, drawn.Height);
        context.DrawImage(image, new Rect(size), rect);
    }
}



// a Wheel's preview: its slices (0 degrees at the top, clockwise), turned by its rotation, the pointer at the top, and
// once it has stopped the winner in front of the darkened rest, as the page draws it
public sealed class WheelPreview : Control
{
    public static readonly StyledProperty<IReadOnlyList<WheelSlice>?> SlicesProperty = AvaloniaProperty.Register<WheelPreview, IReadOnlyList<WheelSlice>?>(nameof(Slices));
    public static readonly StyledProperty<double> RotationProperty = AvaloniaProperty.Register<WheelPreview, double>(nameof(Rotation));
    public static readonly StyledProperty<int> HighlightProperty = AvaloniaProperty.Register<WheelPreview, int>(nameof(Highlight), -1);
    public static readonly StyledProperty<double> MinTextSizeProperty = AvaloniaProperty.Register<WheelPreview, double>(nameof(MinTextSize), 4);

    public IReadOnlyList<WheelSlice>? Slices { get => GetValue(SlicesProperty); set => SetValue(SlicesProperty, value); }
    public double Rotation { get => GetValue(RotationProperty); set => SetValue(RotationProperty, value); }
    public int Highlight { get => GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); } // the winner showing, -1 none
    public double MinTextSize { get => GetValue(MinTextSizeProperty); set => SetValue(MinTextSizeProperty, value); } // slice text, a % of the radius (the theme's)



    static WheelPreview() => AffectsRender<WheelPreview>(SlicesProperty, RotationProperty, HighlightProperty, MinTextSizeProperty);



    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        var r = size / 2 - Math.Max(6, size * 0.06);
        var center = new Point(size / 2, Bounds.Height / 2 + size * 0.03); // at the left: next to the divider
        if (r <= 0) return;

        var slices = Slices ?? [];
        var white = new Pen(new SolidColorBrush(Color.FromArgb(217, 255, 255, 255)), Math.Max(1, size * 0.004));

        if (slices.Count == 0) context.DrawEllipse(new SolidColorBrush(Color.FromArgb(204, 40, 40, 40)), null, center, r, r);

        for (var i = 0; i < slices.Count; i++)
        {
            var slice = slices[i];
            var color = Color.TryParse(slice.Color, out var c) ? c : Colors.Gray;
            context.DrawGeometry(new SolidColorBrush(color), white, Wedge(center, r, slice.Start + Rotation, slice.End + Rotation));

            // the label along the slice's middle, towards the rim: as big as the slice allows, smaller to fit its length
            // (down to the min), then cut with … (as the page draws it)
            var mid = (slice.Start + slice.End) / 2 + Rotation - 90;
            var span = (slice.End - slice.Start) * Math.PI / 180;
            var min = r * MinTextSize / 100;
            var fontSize = Math.Max(min, Math.Min(r * 0.11, r * span * 0.45));
            var width = Fit(slice.Shown, fontSize, double.PositiveInfinity, Brushes.White).Width;
            if (width > r * 0.72) fontSize = Math.Max(min, fontSize * r * 0.72 / width);
            var text = Fit(slice.Shown, fontSize, r * 0.72, Contrast(color));
            using (context.PushTransform(Matrix.CreateTranslation(-text.Width + r * 0.92, -text.Height / 2)
                       * Matrix.CreateRotation(mid * Math.PI / 180) * Matrix.CreateTranslation(center.X, center.Y)))
                context.DrawText(text, new Point(0, 0));
        }

        // the winner: everything else darkens
        if (Highlight >= 0 && Highlight < slices.Count)
            for (var i = 0; i < slices.Count; i++)
                if (i != Highlight)
                    context.DrawGeometry(new SolidColorBrush(Color.FromArgb(166, 0, 0, 0)), null, Wedge(center, r + 1, slices[i].Start + Rotation, slices[i].End + Rotation));

        // the hub and the pointer
        context.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(Color.FromArgb(128, 0, 0, 0)), Math.Max(1, size * 0.006)), center, r * 0.08, r * 0.08);
        var pw = Math.Max(8, size * 0.05);
        var ph = Math.Max(10, size * 0.07);
        var pointer = new StreamGeometry();
        using (var g = pointer.Open())
        {
            g.BeginFigure(new Point(center.X - pw / 2, center.Y - r - ph * 0.55), true);
            g.LineTo(new Point(center.X + pw / 2, center.Y - r - ph * 0.55));
            g.LineTo(new Point(center.X, center.Y - r + ph * 0.45));
            g.EndFigure(true);
        }
        context.DrawGeometry(Brushes.White, new Pen(new SolidColorBrush(Color.FromArgb(153, 0, 0, 0)), Math.Max(1, size * 0.005)), pointer);

        // the winner's name in front
        if (Highlight >= 0 && Highlight < slices.Count)
        {
            var winner = slices[Highlight];
            var fontSize = r * 0.16;
            var text = Fit(winner.Text, fontSize, r * 1.6, Brushes.White);
            var pad = fontSize * 0.5;
            var box = new Rect(center.X - text.Width / 2 - pad, center.Y - fontSize * 0.85, text.Width + pad * 2, fontSize * 1.7);
            var border = Color.TryParse(winner.Color, out var wc) ? wc : Colors.White;
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(235, 15, 15, 15)), new Pen(new SolidColorBrush(border), Math.Max(2, fontSize * 0.12)),
                box, box.Height * 0.25, box.Height * 0.25);
            context.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
        }
    }



    // a slice's wedge from start to end degrees (0 at the top, clockwise)
    private static StreamGeometry Wedge(Point center, double r, double start, double end)
    {
        Point At(double degrees) => new(center.X + r * Math.Sin(degrees * Math.PI / 180), center.Y - r * Math.Cos(degrees * Math.PI / 180));

        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(center, true);
        if (end - start >= 359.99)
        {
            // a whole circle in two halves (one arc can't start and end at the same point)
            g.LineTo(At(start));
            g.ArcTo(At(start + 180), new Size(r, r), 0, false, SweepDirection.Clockwise);
            g.ArcTo(At(start + 360), new Size(r, r), 0, false, SweepDirection.Clockwise);
        }
        else
        {
            g.LineTo(At(start));
            g.ArcTo(At(end), new Size(r, r), 0, end - start > 180, SweepDirection.Clockwise);
        }
        g.EndFigure(true);
        return geometry;
    }



    // the text at that size, cut with … to fit the width
    private static FormattedText Fit(string text, double fontSize, double width, IBrush brush)
    {
        FormattedText Make(string t) => new(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), fontSize, brush);

        var formatted = Make(text);
        for (var cut = text; formatted.Width > width && cut.Length > 1;)
        {
            cut = cut[..^1];
            formatted = Make(cut + "…");
        }
        return formatted;
    }



    // black or white, whichever reads better on the colour
    private static IBrush Contrast(Color color) =>
        0.299 * color.R + 0.587 * color.G + 0.114 * color.B > 150 ? new SolidColorBrush(Color.FromRgb(17, 17, 17)) : Brushes.White;
}



// a Plinko board's preview: the same drawing as its page (the board fitted in, the buckets tinted with their names and
// counts, the walls, the pins, the balls, a finished drop's result in front), redrawn each time the board moves
public sealed class PlinkoPreview : Control
{
    public static readonly StyledProperty<PlinkoFrame?> FrameProperty = AvaloniaProperty.Register<PlinkoPreview, PlinkoFrame?>(nameof(Frame));

    public PlinkoFrame? Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }



    static PlinkoPreview() => AffectsRender<PlinkoPreview>(FrameProperty);



    public override void Render(DrawingContext context)
    {
        if (Frame is not { } frame) return;
        var board = frame.Board;
        var w = Bounds.Width;
        var h = Bounds.Height;
        var scale = Math.Min(w / (board.Right - board.Left), h / (board.Bottom - board.Top));
        if (scale <= 0) return;

        // the board at the left (next to the divider), centred up and down
        Point At(double x, double y) => new((x - board.Left) * scale, h / 2 + (y - (board.Top + board.Bottom) / 2) * scale);

        // the buckets, tinted (their names go on top of everything, below)
        foreach (var bucket in board.Buckets)
        {
            var color = Color.TryParse(bucket.Color, out var c) ? c : Colors.Gray;
            context.FillRectangle(new SolidColorBrush(color, 0.25), new Rect(At(bucket.Left, board.BucketTop), At(bucket.Right, board.Floor)));
        }

        // the walls, floor and dividers
        var wall = new Pen(new SolidColorBrush(Color.FromArgb(217, 255, 255, 255)), Math.Max(1, 0.06 * scale), lineCap: PenLineCap.Round);
        foreach (var s in board.Drawn) context.DrawLine(wall, At(s.X1, s.Y1), At(s.X2, s.Y2));

        // the pins
        var pinFill = new SolidColorBrush(Color.FromRgb(158, 158, 158));
        var pinEdge = new Pen(Brushes.Black, Math.Max(1, 0.03 * scale));
        foreach (var (x, y) in board.Pins()) context.DrawEllipse(pinFill, pinEdge, At(x, y), board.PinRadius * scale, board.PinRadius * scale);

        // the balls
        using (context.PushOpacity(frame.Alpha))
        {
            var ballEdge = new Pen(new SolidColorBrush(Color.FromArgb(153, 0, 0, 0)), Math.Max(1, 0.04 * scale));
            foreach (var ball in frame.Balls)
            {
                var color = Color.TryParse(ball.Color, out var c) ? c : Colors.White;
                context.DrawEllipse(new SolidColorBrush(color), ballEdge, At(ball.X, ball.Y), board.BallRadius * scale, board.BallRadius * scale);
            }
        }

        // each bucket's name over how many have landed in it (0 until one does), in its middle, in front of the balls:
        // both as big as the name fits its width (down to the min, then cut with …)
        var outline = new Pen(new SolidColorBrush(Color.FromArgb(204, 0, 0, 0)), Math.Max(1, scale * 0.05));
        for (var i = 0; i < board.Buckets.Count; i++)
        {
            var bucket = board.Buckets[i];
            var rect = new Rect(At(bucket.Left, board.BucketTop), At(bucket.Right, board.Floor));
            var width = rect.Width * 0.85;
            var size = FitSize(bucket.Shown, PlinkoBoard.LabelMax * scale, PlinkoBoard.LabelMin * scale, width);
            var label = Fit(bucket.Shown, size, width);
            var count = Fit((i < frame.Counts.Count ? frame.Counts[i] : 0).ToString(CultureInfo.InvariantCulture), size, width);
            DrawOutlined(context, label, new Point(rect.Center.X - label.Width / 2, rect.Center.Y - size * 0.6 - label.Height / 2), outline);
            DrawOutlined(context, count, new Point(rect.Center.X - count.Width / 2, rect.Center.Y + size * 0.6 - count.Height / 2), outline);
        }

        // a finished drop's result, in front: a box like the wheel's winner, its border the bucket's colour
        if (frame.Result is { } result)
        {
            using var _ = context.PushOpacity(result.Alpha);
            var size = 1.1 * scale;
            var text = Fit(result.Text, size, (board.Right - board.Left) * scale * 0.75);
            var pad = size * 0.5;
            var center = At(0, board.ResultY);
            var box = new Rect(center.X - text.Width / 2 - pad, center.Y - size * 0.85, text.Width + pad * 2, size * 1.7);
            var border = Color.TryParse(result.Color, out var bc) ? bc : Colors.White;
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(235, 15, 15, 15)), new Pen(new SolidColorBrush(border), Math.Max(2, size * 0.12)),
                box, box.Height * 0.25, box.Height * 0.25);
            context.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
        }
    }



    private static FormattedText Text(string text, double size) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), size, Brushes.White);



    // the biggest size from max down to min the text fits the width at (Fit cuts it if even the min doesn't)
    private static double FitSize(string text, double max, double min, double width)
    {
        var measured = Text(text, max).Width;
        return measured > width ? Math.Max(min, max * width / measured) : max;
    }



    // the text at that size, cut with … to fit the width
    private static FormattedText Fit(string text, double size, double width)
    {
        var formatted = Text(text, size);
        for (var cut = text; formatted.Width > width && cut.Length > 1;)
        {
            cut = cut[..^1];
            formatted = Text(cut + "…", size);
        }
        return formatted;
    }



    // white text with a dark outline, readable on anything
    private static void DrawOutlined(DrawingContext context, FormattedText text, Point at, Pen outline)
    {
        if (text.BuildGeometry(at) is { } geometry) context.DrawGeometry(Brushes.White, outline, geometry);
    }
}



// an Image Party's preview: its canvas (a thin outline) fitted in at the left, each item where it is: an image as it is
// (a gif's first frame), a file it can't show as a box with its name
public sealed class PartyPreview : Control
{
    public static readonly StyledProperty<PartyPreviewFrame?> FrameProperty = AvaloniaProperty.Register<PartyPreview, PartyPreviewFrame?>(nameof(Frame));

    public PartyPreviewFrame? Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }



    static PartyPreview() => AffectsRender<PartyPreview>(FrameProperty);



    public override void Render(DrawingContext context)
    {
        if (Frame is not { } frame || frame.CanvasWidth <= 0 || frame.CanvasHeight <= 0) return;
        var scale = Math.Min(Bounds.Width / frame.CanvasWidth, Bounds.Height / frame.CanvasHeight);
        if (scale <= 0) return;

        var top = (Bounds.Height - frame.CanvasHeight * scale) / 2;
        var line = new Pen(new SolidColorBrush(Color.FromArgb(128, 255, 255, 255)), 1);
        context.DrawRectangle(null, line, new Rect(0.5, top + 0.5, frame.CanvasWidth * scale - 1, frame.CanvasHeight * scale - 1));

        using (context.PushClip(new Rect(0, top, frame.CanvasWidth * scale, frame.CanvasHeight * scale)))
            foreach (var item in frame.Items)
            {
                var rect = new Rect(item.X * scale, top + item.Y * scale, item.Width * scale, item.Height * scale);
                if (frame.Images.TryGetValue(item.Path, out var image) && image != null)
                {
                    context.DrawImage(image, new Rect(image.Size), rect);
                    continue;
                }

                context.DrawRectangle(null, line, rect);
                var name = new FormattedText(System.IO.Path.GetFileName(item.Path), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), Math.Max(8, rect.Height * 0.15), Brushes.White) { MaxTextWidth = Math.Max(1, rect.Width - 4), MaxLineCount = 2 };
                context.DrawText(name, new Point(rect.X + 2, rect.Y + 2));
            }
    }
}



// a Dice widget's preview: its board (a thin outline) fitted in at the left, each die drawn like its page draws it (its
// faces towards the viewer, lit from the top left, numbers on them, a shadow under it that moves off as it bounces up),
// a many-sided die's number big on it once it's landed (its faces are small), the total in front
public sealed class DicePreview : Control
{
    public static readonly StyledProperty<DiceFrame?> FrameProperty = AvaloniaProperty.Register<DicePreview, DiceFrame?>(nameof(Frame));

    public DiceFrame? Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }



    static DicePreview() => AffectsRender<DicePreview>(FrameProperty);



    public override void Render(DrawingContext context)
    {
        if (Frame is not { } frame || frame.BoardWidth <= 0 || frame.BoardHeight <= 0) return;
        var scale = Math.Min(Bounds.Width / frame.BoardWidth, Bounds.Height / frame.BoardHeight);
        if (scale <= 0) return;

        var top = (Bounds.Height - frame.BoardHeight * scale) / 2;
        var board = new Rect(0, top, frame.BoardWidth * scale, frame.BoardHeight * scale);
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(128, 255, 255, 255)), 1), board.Deflate(0.5));

        using var clip = context.PushClip(board);
        using var faded = context.PushOpacity(frame.Alpha);
        var light = new V3(-0.35, -0.55, 0.76).Normalized;

        // the shadows first, under every die
        var shadow = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0));
        foreach (var die in frame.Dice)
        {
            var r = frame.DieSize / 2 * scale;
            context.DrawEllipse(shadow, null, new Point(die.X * scale + die.H * r * 0.3, top + die.Y * scale + die.H * r * 0.5), r * 0.8, r * 0.8);
        }

        foreach (var die in frame.Dice)
        {
            var r = frame.DieSize / 2 * scale * (1 + 0.3 * die.H);
            var center = new Point(die.X * scale, top + die.Y * scale);
            var color = Color.TryParse(die.Color, out var c) ? c : Colors.Red;
            var numberBrush = new SolidColorBrush(Color.TryParse(die.NumberColor, out var n) ? n : Colors.White);
            var edge = new Pen(new SolidColorBrush(Shade(color, 0.45)), Math.Max(1, r * 0.03), lineJoin: PenLineJoin.Round);
            Point On(V3 v) => new(center.X + v.X * r, center.Y + v.Y * r);
            var corners = die.Shape.Vertices.Select(v => On(die.Turn.Apply(v))).ToArray(); // each corner once

            if (die.Shape.IsSurface) DrawSurface(context, die, center, corners, color, numberBrush, light, r, scale);
            else
            {
                // the faces towards the viewer, one geometry per shade (a many-sided die has hundreds: drawn one by one, they lag)
                var shades = new SortedDictionary<int, StreamGeometryContext>();
                var geometries = new Dictionary<int, StreamGeometry>();
                var labels = new List<DieFace>();
                foreach (var face in die.Shape.Faces)
                {
                    var normal = die.Turn.Apply(face.Normal);
                    if (normal.Z <= 1e-3) continue; // facing away

                    var level = (int)Math.Round(32 * Math.Max(0, normal.Dot(light)));
                    if (!shades.TryGetValue(level, out var g))
                    {
                        geometries[level] = new StreamGeometry();
                        shades[level] = g = geometries[level].Open();
                    }
                    g.BeginFigure(corners[face.Corners[0]], true);
                    foreach (var corner in face.Corners.Skip(1)) g.LineTo(corners[corner]);
                    g.EndFigure(true);
                    if (face.Label > 0 && normal.Z >= 0.3) labels.Add(face);
                }
                foreach (var (level, g) in shades)
                {
                    g.Dispose();
                    context.DrawGeometry(new SolidColorBrush(Shade(color, 0.5 + 0.5 * level / 32.0)), edge, geometries[level]);
                }

                // their numbers (foreshortened with them), unless too small to read on stream (under 6 board pixels)
                foreach (var face in labels)
                {
                    var text = DiceNumbers.Text(die.LabelOf(face.Label), die.Shape.Sides);
                    var size = face.Size * r * DiceNumbers.SizeFor(text);
                    if (size / scale < 6) continue;
                    var label = Text(text, Math.Max(1, size), numberBrush);
                    var at = On(die.Turn.Apply(face.Center));
                    var (right, up) = (die.Turn.Apply(face.Right), die.Turn.Apply(face.Up));
                    using (context.PushTransform(new Matrix(right.X, right.Y, -up.X, -up.Y, at.X, at.Y)))
                        context.DrawText(label, new Point(-label.Width / 2, -label.Height / 2));
                }
            }

            // landed: its number big on it (a many-sided die's, or one whose number is underneath, like a d4's)
            if (frame.Landed && die.ShowBig)
            {
                var big = Text(DiceNumbers.Text(die.Result, die.Shape.Sides), r * 0.75, numberBrush);
                var at = new Point(center.X - big.Width / 2, center.Y - big.Height / 2);
                if (big.BuildGeometry(at) is { } geometry) context.DrawGeometry(numberBrush, new Pen(new SolidColorBrush(Shade(color, 0.35)), Math.Max(1, r * 0.06)), geometry);
            }
        }

        // the total, in the middle: a box like the wheel's winner
        if (frame.Total is { } total)
        {
            var size = Math.Max(8, frame.BoardHeight * 0.07 * scale);
            var text = Text($"Total: {total}", size, Brushes.White);
            var pad = size * 0.5;
            var box = new Rect(board.Center.X - text.Width / 2 - pad, board.Center.Y - size * 0.85, text.Width + pad * 2, size * 1.7);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(235, 15, 15, 15)), new Pen(Brushes.White, Math.Max(2, size * 0.12)), box, box.Height * 0.25, box.Height * 0.25);
            context.DrawText(text, new Point(box.Center.X - text.Width / 2, box.Center.Y - text.Height / 2));
        }
    }



    // a surface (a d1's Möbius strip): both sides of a face show, so every face is drawn, the farthest first, lit on
    // whichever side faces the viewer; each edged in its own colour so the seams between faces don't show. Its 1s are
    // drawn just after the faces around them (so the band's near parts still cover them), read from either side
    private static void DrawSurface(DrawingContext context, DiePose die, Point middle, Point[] corners, Color color, IBrush numberBrush, V3 light, double r, double scale)
    {
        var faces = die.Shape.Faces.Select(f => (Face: f, Z: die.Turn.Apply(f.Center).Z, Normal: die.Turn.Apply(f.Normal), One: false)).ToList();
        var order = faces.Concat(faces.Where(f => f.Face.Label > 0).Select(f => f with { Z = f.Z + 0.12, One = true })).OrderBy(f => f.Z);
        foreach (var (face, _, normal, one) in order)
        {
            var side = normal.Z < 0 ? -1 : 1;
            if (one)
            {
                var size = face.Size * r * DiceNumbers.SizeFor("1");
                if (size / scale < 6) continue;
                var label = Text("1", size, numberBrush);
                var center = die.Turn.Apply(face.Center);
                var origin = new Point(middle.X + center.X * r, middle.Y + center.Y * r);
                var (right, up) = (die.Turn.Apply(face.Right), die.Turn.Apply(face.Up));
                using (context.PushTransform(new Matrix(side * right.X, side * right.Y, -up.X, -up.Y, origin.X, origin.Y))) // from behind, its right is the other way
                    context.DrawText(label, new Point(-label.Width / 2, -label.Height / 2));
                continue;
            }

            var lit = Math.Max(0, side * normal.Dot(light));
            var brush = new SolidColorBrush(Shade(color, 0.5 + 0.5 * lit));
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(corners[face.Corners[0]], true);
                foreach (var corner in face.Corners.Skip(1)) g.LineTo(corners[corner]);
                g.EndFigure(true);
            }
            context.DrawGeometry(brush, new Pen(brush, Math.Max(1, r * 0.02), lineJoin: PenLineJoin.Round), geometry);
        }
    }



    private static Color Shade(Color color, double k) =>
        Color.FromRgb((byte)Math.Clamp(color.R * k, 0, 255), (byte)Math.Clamp(color.G * k, 0, 255), (byte)Math.Clamp(color.B * k, 0, 255));



    private static FormattedText Text(string text, double size, IBrush brush) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), size, brush);
}
