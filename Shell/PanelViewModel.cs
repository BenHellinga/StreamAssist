using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Shell;



public partial class PanelViewModel : ViewModelBase
{
    private readonly WindowLayoutModel _layout;
    private readonly string _layoutKey;

    private GridLength _oldLength;
    private bool _isVisible;

    [ObservableProperty] private GridLength _length;
    [ObservableProperty] private double _minLength;
    [ObservableProperty] private GridLength _splitterLength;
    [ObservableProperty] private bool _isShown; // its splitter only shows with it (the splitter's style gives it a fixed width)

    [ObservableProperty] private ViewModelBase? _content;

    // everything it has shown, kept with its view so showing it again is instant (the tabs own and dispose them)
    public KeptPages Pages { get; } = new();



    // constructor



    // layoutKey is the name this panel's size is saved under in the window layout
    public PanelViewModel(WindowLayoutModel layout, string layoutKey, double defaultLength = 200)
    {
        _layout = layout;
        _layoutKey = layoutKey;

        _oldLength = new(_layout.GetPanelSize(_layoutKey, defaultLength));
        _isVisible = false;

        _length = new(0);
        _minLength = 0;
        _splitterLength = new(0);
        _isShown = false;

        _content = null;

        _layout.PanelSizeChanged += OnLayoutPanelSizeChanged;
    }



    // setters



    // shows this content (null hides the panel); the one shown before is kept, its tab disposes it
    public void TransferContent(ViewModelBase? content)
    {
        if (content != null ^ _isVisible)
            SetIsVisibile(!_isVisible);

        Content = content;
        Pages.Show(content);
    }



    // content its tab disposed: its view goes too
    public void Forget(ViewModelBase? content)
    {
        if (content == null) return;
        if (Content == content) TransferContent(null);
        Pages.Forget(content);
    }



    public void SetIsVisibile(bool isVisible)
    {
        _isVisible = isVisible;

        if (isVisible)
        {
            Length = _oldLength;
            MinLength = 100;
            SplitterLength = GridLength.Auto; // the splitter's style: LineGap, the line, LineGap
            IsShown = true;
        }
        else
        {
            _oldLength = Length;

            Length = new(0);
            MinLength = 0;
            SplitterLength = new(0);
            IsShown = false;
        }
    }



    // ui events



    // the splitter was dragged (Length is bound two-way to the grid column/row)
    partial void OnLengthChanged(GridLength value)
    {
        if (_isVisible && value.IsAbsolute) _layout.SetPanelSize(_layoutKey, value.Value);
    }



    // model events



    // something else (e.g. an action) changed this panel's size
    private void OnLayoutPanelSizeChanged(string panel, double size)
    {
        if (panel != _layoutKey) return;

        if (_isVisible) Length = new(size);
        else _oldLength = new(size);
    }



    // disposal



    public override void Dispose()
    {
        _layout.PanelSizeChanged -= OnLayoutPanelSizeChanged;
    }
}
