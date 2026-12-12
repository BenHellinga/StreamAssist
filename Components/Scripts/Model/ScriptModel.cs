using System.Collections.Generic;
using StreamAssist.Components.Blocks.Model;

namespace StreamAssist.Components.Scripts.Model;



// one script: its name (what Run Script finds it by) and its binding, run by Run Script blocks rather than a trigger
// of its own
public sealed class ScriptModel : NamedBinding
{
    protected override string Kind => "script";



    // runs it with these parameters, in the background (false if there's nothing to run, or it's off)
    public bool TryRun(IReadOnlyDictionary<string, string> parameters)
    {
        if (Bindable == null || Bindable.IsDisabled) return false;

        Bindable.TriggerOnce(parameters);
        return true;
    }
}
