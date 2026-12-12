using StreamAssist.Components.Blocks.Model;

namespace StreamAssist.Components.Dashboard.Model;



// one row of a button dock: its name, and the binding it runs when pressed (like a redeem row's)
public sealed class DockButton : NamedBinding
{
    protected override string Kind => "button";



    // pressed: runs the binding, false if there's none or it's disabled (nothing to report)
    public bool TryRun()
    {
        if (Bindable == null || Bindable.IsDisabled) return false;

        Bindable.TriggerOnce();
        return true;
    }
}
