using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StreamAssist.Core.Mvvm;



// pages that stay made once they've been shown (their views too), with one of them shown at a time: switching back to
// one only shows it again, instead of building every control on it from scratch. The view is an ItemsControl over
// Pages with a Panel to lay them on top of each other, each item visible while IsShown (hidden controls aren't laid out
// or drawn). Whoever made a page disposes it; Forget only stops showing it
public sealed class KeptPages
{
    public ObservableCollection<KeptPage> Pages { get; } = [];



    // shows this page (kept from now on), hides the rest; null hides them all
    public void Show(ViewModelBase? content)
    {
        if (content != null && Pages.All(p => p.Content != content)) Pages.Add(new(content));
        foreach (var page in Pages) page.IsShown = page.Content == content;
    }



    // a page that's gone (disposed by whoever made it): its view goes too
    public void Forget(ViewModelBase? content)
    {
        if (Pages.FirstOrDefault(p => p.Content == content) is { } page) Pages.Remove(page);
    }
}



// one kept page: what it shows, and whether it's the one shown
public sealed partial class KeptPage(ViewModelBase content) : ObservableObject
{
    [ObservableProperty] private bool _isShown;

    public ViewModelBase Content { get; } = content;
}



// a page told when it's shown again or hidden (it's kept, not made again), e.g. to stop following a selection the tab
// shown now shares with it
public interface IShownPage
{
    void OnShown();
    void OnHidden();
}
