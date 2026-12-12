using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Dragging;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Widgets.UI;



// one kind of widget in the widget list, dragged into the widgets to add one
public sealed class WidgetCardViewModel(WidgetKind kind) : ViewModelBase, IDraggable
{
    public string Name => WidgetModel.KindTitle(kind);

    public string Description => kind switch
    {
        WidgetKind.MicBounce => "An image that rises as you talk, higher the louder you are, with an idle and a talking image",
        WidgetKind.ImageParty => "Images and gifs bouncing around the screen like a DVD logo, each for its own time, with a binding for when one hits a corner",
        WidgetKind.Clip => "Plays Twitch clips with sound in Twitch's player, queued, e.g. a random one from a channel you shout out",
        WidgetKind.Plinko => "A triangle of pins that balls drop through into buckets at the bottom, as wide as their weights, with pin and land sounds; drops are queued",
        WidgetKind.Dice => "Dice of any number of sides thrown onto a board, tumbling to a stop on fair numbers, with their total and hit and land sounds; rolls are queued",
        WidgetKind.Alert => "An image, gif or video with text under it that fades in and out for a time (or its video's length), with its sound; alerts are queued",
        WidgetKind.Meter => "A meter that fills up a step at a time, raised and lowered by scripts or its box; while it's full, its alarm region flashes its text between spinning siren lights with an alarm sound",
        _ => "A wheel of options with colours and weights that spins and lands on a winner, with tick and win sounds; spins are queued",
    };



    public object? GetDragPayload() => new NewWidgetPayload(kind);



    public override void Dispose() { }
}
