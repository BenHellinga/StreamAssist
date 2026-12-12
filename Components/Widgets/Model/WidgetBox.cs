using System;
using System.Text.Json.Serialization;

namespace StreamAssist.Components.Widgets.Model;



// where a widget is on its canvas, in the canvas's pixels: its box's top left corner (before it's turned), its size,
// and its turn (degrees clockwise round its middle, -180 to 180). Filling its canvas, its box is the whole canvas,
// unturned; the rest is kept for when it stops. Its page is drawn at exactly the box's size
public sealed record WidgetBox(
    [property: JsonPropertyName("x")] double X,
    [property: JsonPropertyName("y")] double Y,
    [property: JsonPropertyName("width")] double Width,
    [property: JsonPropertyName("height")] double Height,
    [property: JsonPropertyName("rotation")] double Rotation = 0,
    [property: JsonPropertyName("fillsCanvas")] bool FillsCanvas = false)
{
    // constants



    public const double MinSize = 8;
    public const double MaxSize = 16384;
    public const double MaxOffset = 100000; // how far off its canvas a box may be (any further is a typo)



    // public api



    // what's wrong with it ("" if nothing)
    public string Problem()
    {
        if (!double.IsFinite(X) || !double.IsFinite(Y) || Math.Abs(X) > MaxOffset || Math.Abs(Y) > MaxOffset)
            return $"its position is -{MaxOffset} to {MaxOffset}";
        if (!(Width is >= MinSize and <= MaxSize) || !(Height is >= MinSize and <= MaxSize))
            return $"its width and height are {MinSize} to {MaxSize}";
        if (!double.IsFinite(Rotation)) return "its rotation isn't a number";
        return "";
    }



    // the same box, its turn put in -180 to 180 and its numbers rounded to a hundredth (dragging gives long fractions)
    public WidgetBox Tidied()
    {
        var turn = Math.IEEERemainder(Rotation, 360);
        if (turn <= -180) turn += 360;
        return this with { X = Round(X), Y = Round(Y), Width = Round(Width), Height = Round(Height), Rotation = Round(turn) };
    }



    // the box with its middle on a point
    public WidgetBox CentredOn(double x, double y) => this with { X = x - Width / 2, Y = y - Height / 2 };



    // helpers



    private static double Round(double value) => Math.Round(value, 2);
}
