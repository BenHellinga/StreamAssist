using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Utilities;
using StreamAssist.Scripting;

namespace StreamAssist.Components.Widgets.Containers;



public class DropPlinkoBlock : ContainerBlock
{
    // info



    [JsonIgnore] public override string Name => "Drop Plinko";
    [JsonIgnore] public override string Description => "Queues a drop of Balls balls on the plinko widget named in Widget (after the drops already waiting) and carries on straight away (they drop in one at a time once its turn comes). As each ball lands, When Each Lands runs with this run's parameters as they were at the start, plus {bucket} and {ball} (its number in this drop). Once they all have, the result shows in front of the board for its Result Time; once it's gone, When Done runs with {result} (the bucket most landed in, or the sum, as the widget's Result is set) and {results} (every bucket, in the order they landed). Skipped or taken out of the queue, When Done doesn't run. Turned off: nothing happens.";
    [JsonIgnore] public override string? Subgroup => "Plinko";



    // private



    private readonly MenuSlot _widget;
    private readonly ValueSlot<int> _balls;
    private readonly BlockSlot _whenEachLands;
    private readonly BlockSlot _whenDone;
    private readonly IReadOnlyList<BlockSlotBase> _slots;



    // public



    [JsonIgnore] public override IReadOnlyList<BlockSlotBase> Slots => _slots;



    // json



    [JsonInclude] [JsonPropertyName("widget")]
    private ValueSlotData JsonWidget
    {
        get => _widget.GetData();
        set => _widget.LoadData(value);
    }

    [JsonInclude] [JsonPropertyName("balls")]
    private ValueSlotData JsonBalls
    {
        get => _balls.GetData();
        set => _balls.LoadData(value);
    }

    [JsonInclude] [JsonPropertyName("whenEachLands")]
    private PendingBlockData? JsonWhenEachLands
    {
        get => _whenEachLands.GetData();
        set => _whenEachLands.LoadData(value);
    }

    [JsonInclude] [JsonPropertyName("whenDone")]
    private PendingBlockData? JsonWhenDone
    {
        get => _whenDone.GetData();
        set => _whenDone.LoadData(value);
    }



    // constructor



    public DropPlinkoBlock()
    {
        _widget = WidgetBlocks.WidgetSlot(WidgetKind.Plinko);
        _balls = new("Balls");
        _balls.SetText("1");
        _whenEachLands = new("When Each Lands", typeof(ExecutableBlock));
        _whenDone = new("When Done", typeof(ExecutableBlock));
        _slots = [_widget, _balls, _whenEachLands, _whenDone];

        TrackSlots();
    }



    // execute



    protected override async Task ExecuteAsync(TriggerContext context)
    {
        var widget = await _widget.EvaluateAsync(context);
        var balls = await _balls.EvaluateAsync(context);

        // the callbacks get this run's parameters as they are now
        var start = new TriggerContext(TriggerPhase.Once, context.CancellationToken, context.Parameters);
        var lands = UiThread.Later<string, int>((bucket, ball) => RunWhenEachLands(start, bucket, ball));
        var ended = UiThread.Later<RunOutcome, (IReadOnlyList<string> Buckets, string Result)>((outcome, result) =>
        {
            if (outcome == RunOutcome.Finished) RunWhenDone(start, result.Buckets, result.Result);
        })!;
        Api(context).WidgetsApi.DropPlinko(widget, balls, null, "Block", null, lands, ended);
    }



    // each landing runs with its own copy, so two balls landing close together don't share {bucket}
    private void RunWhenEachLands(TriggerContext start, string bucket, int ball)
    {
        if (start.CancellationToken.IsCancellationRequested || _whenEachLands.Block is not ExecutableBlock block) return;

        var context = new TriggerContext(TriggerPhase.Once, start.CancellationToken, start.Parameters);
        context.SetParameter("bucket", bucket);
        context.SetParameter("ball", ball.ToString());
        _ = block.SafeRunAsync(context);
    }



    private void RunWhenDone(TriggerContext start, IReadOnlyList<string> results, string result)
    {
        if (start.CancellationToken.IsCancellationRequested || _whenDone.Block is not ExecutableBlock block) return;

        var context = new TriggerContext(TriggerPhase.Once, start.CancellationToken, start.Parameters);
        context.SetParameter("results", string.Join(", ", results));
        context.SetParameter("result", result);
        _ = block.SafeRunAsync(context);
    }
}
