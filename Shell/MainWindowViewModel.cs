using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using StreamAssist.Components.OutputConsole.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Input.UI;
using StreamAssist.Core.Mvvm;
using StreamAssist.Core.Persistence;
using StreamAssist.Components.Input.Background;
using StreamAssist.Components.Input.Model;
using StreamAssist.Components.OutputConsole.UI;
using StreamAssist.Components.Audio.Background;
using StreamAssist.Components.Audio.Model;
using StreamAssist.Components.Connections.UI;
using StreamAssist.Components.Chatbot.Background;
using StreamAssist.Core.Connections;
using StreamAssist.Components.Chatbot.Model;
using StreamAssist.Components.Chatbot.UI;
using StreamAssist.Components.OBS.Background;
using StreamAssist.Components.OBS.Model;
using StreamAssist.Components.Discord.Background;
using StreamAssist.Components.Discord.Model;
using StreamAssist.Components.Spotify.Background;
using StreamAssist.Components.Data.Background;
using StreamAssist.Components.Data.Model;
using StreamAssist.Components.Data.UI;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.CSharp.Api;
using StreamAssist.Components.CSharp.Background;
using StreamAssist.Core.Utilities;
using StreamAssist.Components.Spotify.Model;
using StreamAssist.Components.Dashboard.Background;
using StreamAssist.Components.Dashboard.Model;
using StreamAssist.Components.Scripts.Background;
using StreamAssist.Components.Scripts.Model;
using StreamAssist.Components.Scripts.UI;
using StreamAssist.Components.Widgets.Background;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Components.Widgets.UI;
using StreamAssist.Components.Dashboard.UI;
using StreamAssist.Components.Theme.Background;
using StreamAssist.Components.Theme.Model;
using StreamAssist.Components.Theme.UI;

namespace StreamAssist.Shell;



public partial class MainWindowViewModel : ViewModelBase
{
    // models
    private WindowLayoutModel _windowLayoutModel;
    private InputComponentModel _inputComponentModel;
    private ChatbotComponentModel _chatbotComponentModel;
    private AudioComponentModel _audioComponentModel;
    private ObsComponentModel _obsComponentModel;
    private SpotifyComponentModel _spotifyComponentModel;
    private DiscordComponentModel _discordComponentModel;
    private DataModel _dataModel;
    private DashboardComponentModel _dashboardComponentModel;
    private ThemeComponentModel _themeComponentModel;
    private WidgetsComponentModel _widgetsComponentModel;
    private ScriptsComponentModel _scriptsComponentModel;

    // managers
    private WindowLayoutSaveManager _windowLayoutSaveManager;
    private InputComponentManager _inputComponentManager;
    private ChatbotSaveManager _chatbotSaveManager;
    private ChatbotManager _chatbotManager;
    private ChatCommandManager _chatCommandManager;
    private ChatEventManager _chatEventManager;
    private AudioSaveManager _audioSaveManager;

    private VoicemeeterManager _voicemeeterManager; // this should go in an AudioComponentManager
    private ObsSaveManager _obsSaveManager;
    private ObsManager _obsManager;
    private SpotifySaveManager _spotifySaveManager;
    private SpotifyManager _spotifyManager;
    private DiscordSaveManager _discordSaveManager;
    private DiscordManager _discordManager;
    private DataStore _dataStore;
    private DashboardSaveManager _dashboardSaveManager;
    private readonly UndoHistory _undoHistory;
    private TimerManager _timerManager;
    private AppStartedManager _appStartedManager;
    private ThemeManager _themeManager;
    private WidgetsSaveManager _widgetsSaveManager;
    private WidgetManager _widgetManager;
    private ScriptsSaveManager _scriptsSaveManager;
    private readonly ScriptManager _scriptManager;

    // main view models
    private readonly OutputConsoleViewModel _outputConsoleViewModel;
    private PanelViewModel _outputConsolePanelViewModel;
    private PanelViewModel _bottomPanelViewModel;
    private PanelViewModel _sidePanelViewModel;

    // tabs
    private ObservableCollection<ViewModelTabItem> _tabs;
    private Dictionary<string, string> _tabFiles; // tab → the file it shows, the tab is replaced by a notice while it can't be read
    [ObservableProperty] private ViewModelTabItem _selectedTab;
    [ObservableProperty] private ViewModelBase _activeContent;

    // every tab opened so far, kept (with its side and bottom panel pages, and their views) so switching back is instant:
    // building a tab's controls is what made switching slow. A tab is made again only when the file it shows breaks
    // or is mended
    private readonly Dictionary<ViewModelTabItem, TabPages> _openedTabs = [];
    private sealed record TabPages(ViewModelBase Main, ViewModelBase? Side, ViewModelBase? Bottom);
    public KeptPages MainPages { get; } = new();

    // public getter properties
    public WindowLayoutModel WindowLayout => _windowLayoutModel;
    public InputComponentManager InputComponentManager => _inputComponentManager;

    public PanelViewModel OutputConsolePanel => _outputConsolePanelViewModel;
    public PanelViewModel SidePanel => _sidePanelViewModel;
    public PanelViewModel BottomPanel => _bottomPanelViewModel;
    public ObservableCollection<ViewModelTabItem> Tabs => _tabs;



    // constructor



    public MainWindowViewModel()
    {
        // config files report problems to the console (before anything loads)

        JsonFileStore.ReportError = AppLog.WriteError;
        JsonFileStore.ReportWarning = AppLog.WriteWarning;
        AppPaths.EnsureAssetFolders(); // Assets/Sounds, Images, Videos, for the user's files

        // every config file changed since its last backup (e.g. edited while the app was closed) is backed up before
        // anything loads or saves; data.db only now, while nothing has it open
        ConfigBackups.RecordOpen();
        BackUpChangedConfig("opened", withData: true);
        ConfigBackups.PruneAll(); // what's expired goes (see ConfigBackups), also a deleted script's

        // runs (blocks, C# scripts) go on background threads from here on, so a busy one never freezes the app
        UiThread.RunsInBackground = true;

        // the theme next, so the window is drawn with it from the start

        var freshTheme = !JsonFileStore.Exists(ThemeManager.FileName);
        _themeComponentModel = ThemeManager.Load();
        if (freshTheme) _themeComponentModel.Configs.TryCreate(ConfigSet<ThemeConfigModel>.DefaultName);
        _themeManager = new(_themeComponentModel); // reads the shipped defaults, applies the user's changes, saves new ones

        // data (tables and variables) before the other models, so blocks loading below can already look up variables

        _dataModel = new();
        _dataStore = new(_dataModel, System.IO.Path.Combine(JsonFileStore.RootDir, "data.db")); // loads it, then saves every change
        GlobalContext.DataModel = _dataModel;
        // {var.name} in a block's text: read on the UI thread, after waiting while another run has the variable locked
        TriggerContext.VariableText = name =>
        {
            ScriptLocks.WaitUntilFree(DataScriptApi.VariableKey(name), $"variable {name}", default);
            return UiThread.Run(() => _dataModel.VariableKind(name) != null && _dataModel.TryGetVariable(name, out _, out var value) ? ValueTypes.ToText(value) : null);
        };

        // C# scripts (Config/Scripts) before the models: a binding loaded as a copy of another gets its own script file

        _scriptManager = new(System.IO.Path.Combine(JsonFileStore.RootDir, "Scripts"));
        BindableModel.Scripts = _scriptManager;
        GlobalContext.ScriptManager = _scriptManager;

        // models (a tab whose file doesn't exist yet, the first time, starts with a config named Default so it can be used
        // right away; deleting every config later leaves it with none, and that's what's saved)

        var freshInput = !JsonFileStore.Exists(InputSaveManager.FileName);
        var freshChatbot = !JsonFileStore.Exists(ChatbotSaveManager.FileName);
        var freshDashboard = !JsonFileStore.Exists(DashboardSaveManager.FileName);
        var freshWidgets = !JsonFileStore.Exists(WidgetsSaveManager.FileName);
        var freshScripts = !JsonFileStore.Exists(ScriptsSaveManager.FileName);

        _windowLayoutModel = WindowLayoutSaveManager.Load();
        _inputComponentModel = JsonFileStore.Load<InputComponentModel>(InputSaveManager.FileName);
        _chatbotComponentModel = ChatbotSaveManager.Load();
        _audioComponentModel = AudioSaveManager.Load();
        _obsComponentModel = ObsSaveManager.Load();
        _spotifyComponentModel = SpotifySaveManager.Load();
        _discordComponentModel = DiscordSaveManager.Load();
        _dashboardComponentModel = DashboardSaveManager.Load();
        _widgetsComponentModel = WidgetsSaveManager.Load();
        _scriptsComponentModel = ScriptsSaveManager.Load();

        if (freshInput) _inputComponentModel.ListModel.Configs.TryCreate(ConfigSet<InputConfigModel>.DefaultName);
        if (freshChatbot)
        {
            _chatbotComponentModel.ChatConfigs.TryCreate(ConfigSet<ChatConfigModel>.DefaultName);
            _chatbotComponentModel.EventsConfigs.TryCreate(ConfigSet<EventsConfigModel>.DefaultName);
        }
        if (freshDashboard) _dashboardComponentModel.Configs.TryCreate(ConfigSet<DashboardConfigModel>.DefaultName);
        if (freshWidgets) _widgetsComponentModel.Configs.TryCreate(ConfigSet<WidgetsConfigModel>.DefaultName);
        if (freshScripts) _scriptsComponentModel.Configs.TryCreate(ConfigSet<ScriptsConfigModel>.DefaultName);

        // every binding is loaded: scripts none of them has are backed up and deleted (unless a file couldn't be read, then
        // its bindings' scripts would look unused), and the rest compile in the background
        if (!JsonFileStore.AnyBroken) _scriptManager.SweepUnused(BindableModel.LiveScriptIds);
        _scriptManager.CompileAll();

        // managers

        _windowLayoutSaveManager = new(_windowLayoutModel);
        _inputComponentManager = new(_inputComponentModel);
        _chatbotSaveManager = new(_chatbotComponentModel);
        _chatbotManager = new(_chatbotComponentModel);
        _chatCommandManager = new(_chatbotComponentModel, _chatbotManager);
        _chatEventManager = new(_chatbotComponentModel, _chatbotManager);

        _audioSaveManager = new(_audioComponentModel);
        _voicemeeterManager = new(_audioComponentModel); // connects if connect on startup is ticked

        _obsSaveManager = new(_obsComponentModel);
        _obsManager = new(_obsComponentModel); // connects if connect on startup is ticked

        _dashboardSaveManager = new(_dashboardComponentModel);
        _timerManager = new(_dashboardComponentModel);

        _widgetsSaveManager = new(_widgetsComponentModel);
        _scriptsSaveManager = new(_scriptsComponentModel);
        _widgetManager = new(_widgetsComponentModel, _inputComponentManager.GetMicrophoneManager(), _themeComponentModel, _obsManager); // starts the widget server if start on startup is ticked

        _spotifySaveManager = new(_spotifyComponentModel);
        _spotifyManager = new(_spotifyComponentModel); // connects if connect on startup is ticked

        _discordSaveManager = new(_discordComponentModel);
        _discordManager = new(_discordComponentModel); // connects if connect on startup is ticked

        // global context

        GlobalContext.InputComponentModel = _inputComponentModel;
        GlobalContext.DeviceInputManager = _inputComponentManager.GetInputManager();
        GlobalContext.VoicemeeterManager = _voicemeeterManager;
        GlobalContext.AudioComponentModel = _audioComponentModel;
        GlobalContext.WindowLayoutModel = _windowLayoutModel;
        GlobalContext.ChatbotComponentModel = _chatbotComponentModel;
        GlobalContext.ChatbotManager = _chatbotManager;
        GlobalContext.ObsComponentModel = _obsComponentModel;
        GlobalContext.ObsManager = _obsManager;
        GlobalContext.SpotifyComponentModel = _spotifyComponentModel;
        GlobalContext.SpotifyManager = _spotifyManager;
        GlobalContext.DiscordComponentModel = _discordComponentModel;
        GlobalContext.DiscordManager = _discordManager;
        GlobalContext.DashboardComponentModel = _dashboardComponentModel;
        GlobalContext.ThemeComponentModel = _themeComponentModel;
        GlobalContext.WidgetsComponentModel = _widgetsComponentModel;
        GlobalContext.ScriptsComponentModel = _scriptsComponentModel;

        // Ctrl+Z / Ctrl+Y: every tab's configs, from as they were loaded
        _undoHistory = new();
        _undoHistory.Track(_inputComponentModel.ListModel.Configs);
        _undoHistory.Track(_chatbotComponentModel.ChatConfigs);
        _undoHistory.Track(_chatbotComponentModel.EventsConfigs);
        _undoHistory.Track(_dashboardComponentModel.Configs);
        _undoHistory.Track(_widgetsComponentModel.Configs);
        _undoHistory.Track(_scriptsComponentModel.Configs);
        _undoHistory.Track(_themeComponentModel.Configs);
        GlobalContext.UndoHistory = _undoHistory;

        // the App Started event, once the startup connection attempts are over (set up last, it uses the managers)

        _appStartedManager = new(_chatbotComponentModel, () =>
            _chatbotManager.StreamerConnection == ConnectionStatus.Connecting || _chatbotManager.BotConnection == ConnectionStatus.Connecting
            || _voicemeeterManager.Status == ConnectionStatus.Connecting || _obsManager.Status == ConnectionStatus.Connecting
            || _spotifyManager.Status == ConnectionStatus.Connecting || _discordManager.Status == ConnectionStatus.Connecting);

        // view models

        _outputConsolePanelViewModel = new(_windowLayoutModel, WindowLayoutModel.OutputConsolePanel);
        _outputConsoleViewModel = new OutputConsoleViewModel();
        _outputConsolePanelViewModel.TransferContent(_outputConsoleViewModel);
        _sidePanelViewModel = new(_windowLayoutModel, WindowLayoutModel.SidePanel);
        _bottomPanelViewModel = new(_windowLayoutModel, WindowLayoutModel.BottomPanel);

        // tab
        _tabFiles = new()
        {
            ["Dashboard"] = DashboardSaveManager.FileName,
            ["Input"] = InputSaveManager.FileName,
            ["Chat"] = "chatbot",
            ["Events"] = "chatbot",
            ["Widgets"] = WidgetsSaveManager.FileName,
            ["Scripts"] = ScriptsSaveManager.FileName,
            ["Connections"] = CredentialStore.FileName,
        };
        _tabs = [
            new("Dashboard", () => Guarded("Dashboard", () => DashboardComponentViewModel.ActivateTab(_dashboardComponentModel, _windowLayoutModel, _sidePanelViewModel, _bottomPanelViewModel))),
            new("Input", () => Guarded("Input", () => InputComponentViewModel.ActivateTab(_inputComponentModel, _inputComponentManager, _windowLayoutModel, _sidePanelViewModel, _bottomPanelViewModel))),
            new("Chat", () => Guarded("Chat", () => ChatbotComponentViewModel.ActivateChatTab(_chatbotComponentModel, _windowLayoutModel, _sidePanelViewModel, _bottomPanelViewModel))),
            new("Events", () => Guarded("Events", () => ChatbotComponentViewModel.ActivateEventsTab(_chatbotComponentModel, _windowLayoutModel, _sidePanelViewModel, _bottomPanelViewModel))),
            new("Widgets", () => Guarded("Widgets", () => WidgetsComponentViewModel.ActivateTab(_widgetsComponentModel, _inputComponentModel.ListModel, _windowLayoutModel, _sidePanelViewModel, _bottomPanelViewModel))),
            new("Scripts", () => Guarded("Scripts", () => ScriptsComponentViewModel.ActivateTab(_scriptsComponentModel, _windowLayoutModel, _sidePanelViewModel, _bottomPanelViewModel))),
            new("Data", () => DataComponentViewModel.ActivateTab(_dataModel, _sidePanelViewModel, _bottomPanelViewModel)),
            new("Connections", () => Guarded("Connections", () => ConnectionsComponentViewModel.ActivateTab(_chatbotComponentModel, _chatbotManager, _audioComponentModel, _voicemeeterManager, _obsComponentModel, _obsManager, _spotifyComponentModel, _spotifyManager, _discordComponentModel, _discordManager, _widgetsComponentModel, _widgetManager, _sidePanelViewModel, _bottomPanelViewModel))),
            new("Themes", () => ThemeComponentViewModel.ActivateTab(_themeComponentModel, _sidePanelViewModel, _bottomPanelViewModel)),
        ];

        // reopen the last selected tab (set through the field so the content is only created once)
        _selectedTab = _tabs.FirstOrDefault(t => t.Label == _windowLayoutModel.SelectedTab) ?? _tabs[0];
        _activeContent = ShowTab(_selectedTab);
        _selectedTab.IsSelected = true;

        _windowLayoutModel.SelectedTabChanged += OnLayoutSelectedTabChanged;
        JsonFileStore.BrokenChanged += OnFileBrokenChanged;
    }



    // tab callbacks



    // a tab button was clicked (or a drag hovered over it)
    [RelayCommand] private void OnTabPressed(ViewModelTabItem tab) => SelectedTab = tab;



    partial void OnSelectedTabChanged(ViewModelTabItem value)
    {
        foreach (var tab in _tabs) tab.IsSelected = tab == value;

        (ActiveContent as IShownPage)?.OnHidden();
        ActiveContent = ShowTab(value);

        _windowLayoutModel.SetSelectedTab(value.Label);
    }



    // at startup (the window, once it's open): every tab is made and laid out once, so even the first switch to one is
    // as quick as switching back (a page that's only made but hidden isn't laid out). layOut is the window's layout
    // pass, done while each is the one shown; it all happens in one go, so only the selected tab is ever drawn
    public void PrepareEveryTab(System.Action layOut)
    {
        var selected = SelectedTab;
        foreach (var tab in _tabs.Where(t => t != selected).Append(selected))
        {
            (ActiveContent as IShownPage)?.OnHidden();
            ActiveContent = ShowTab(tab);
            if (tab != selected) layOut();
        }
    }



    // something else (e.g. an action) changed the selected tab
    private void OnLayoutSelectedTabChanged(string? label)
    {
        var tab = _tabs.FirstOrDefault(t => t.Label == label);
        if (tab != null && tab != SelectedTab) SelectedTab = tab;
    }



    // a file became unreadable or was backed up: each opened tab showing it switches between the notice and its
    // content (made again when it's next shown)
    private void OnFileBrokenChanged(string file) => Dispatcher.UIThread.Post(() =>
    {
        foreach (var tab in _openedTabs.Keys.Where(t => _tabFiles.TryGetValue(t.Label, out var shown) && shown == file).ToList())
            CloseTab(tab);

        if (!_openedTabs.ContainsKey(SelectedTab)) ActiveContent = ShowTab(SelectedTab);
    });



    // helpers



    // shows a tab: made the first time (its activator fills the side and bottom panels), shown again after that
    private ViewModelBase ShowTab(ViewModelTabItem tab)
    {
        if (_openedTabs.TryGetValue(tab, out var pages))
        {
            _sidePanelViewModel.TransferContent(pages.Side);
            _bottomPanelViewModel.TransferContent(pages.Bottom);
            (pages.Main as IShownPage)?.OnShown();
        }
        else
        {
            var main = tab.CreateTabViewModel();
            pages = new(main, _sidePanelViewModel.Content, _bottomPanelViewModel.Content);
            _openedTabs[tab] = pages;
        }

        MainPages.Show(pages.Main);
        return pages.Main;
    }



    // a tab's pages go (disposed, their views dropped)
    private void CloseTab(ViewModelTabItem tab)
    {
        if (!_openedTabs.Remove(tab, out var pages)) return;

        MainPages.Forget(pages.Main);
        _sidePanelViewModel.Forget(pages.Side);
        _bottomPanelViewModel.Forget(pages.Bottom);
        pages.Main.Dispose();
        pages.Side?.Dispose();
        pages.Bottom?.Dispose();
    }



    // the tab's content, or the broken file notice while its file can't be read
    private ViewModelBase Guarded(string tab, System.Func<ViewModelBase> create) =>
        _tabFiles.TryGetValue(tab, out var file) && JsonFileStore.IsBroken(file)
            ? BrokenFileViewModel.ActivateTab(file, _sidePanelViewModel, _bottomPanelViewModel)
            : create();



    // disposal



    public void Undo() => _undoHistory.Undo();



    public void Redo() => _undoHistory.Redo();



    public override void Dispose()
    {
        _undoHistory.Dispose();
        _windowLayoutModel.SelectedTabChanged -= OnLayoutSelectedTabChanged;
        JsonFileStore.BrokenChanged -= OnFileBrokenChanged;

        foreach (var tab in _openedTabs.Keys.ToList()) CloseTab(tab);
        _outputConsoleViewModel.Dispose();

        _bottomPanelViewModel.Dispose();
        _sidePanelViewModel.Dispose();
        _outputConsolePanelViewModel.Dispose();

        _voicemeeterManager.Dispose();
        _audioSaveManager.Dispose();

        _obsManager.Dispose();
        _obsSaveManager.Dispose();

        _spotifyManager.Dispose();
        _spotifySaveManager.Dispose();

        _discordManager.Dispose();
        _discordSaveManager.Dispose();

        _dataStore.Dispose();

        _widgetManager.Dispose();
        _widgetsSaveManager.Dispose();
        _widgetsComponentModel.Dispose();
        _scriptsSaveManager.Dispose();
        _scriptsComponentModel.Dispose();
        _scriptManager.Dispose();

        _timerManager.Dispose();
        _appStartedManager.Dispose();
        _dashboardSaveManager.Dispose();
        _dashboardComponentModel.Dispose();

        _chatCommandManager.Dispose();
        _chatEventManager.Dispose();
        _chatbotManager.Dispose();
        _chatbotSaveManager.Dispose();
        _inputComponentManager.Dispose();
        _windowLayoutSaveManager.Dispose();
        _themeManager.Dispose();

        // the save managers have written their last changes: what changed this session is backed up
        BackUpChangedConfig("closed", withData: false);
    }



    private static void BackUpChangedConfig(string note, bool withData)
    {
        foreach (var (file, error) in ConfigBackups.BackUpChanged(note, withData)) AppLog.WriteWarning($"can't back up {file} ({error})");
    }
}
