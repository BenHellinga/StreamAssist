using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Chatbot.Actions;
using StreamAssist.Components.Chatbot.ChatBlocks;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Chatbot.Model;



// everything the chatbot is configured with: the twitch app credentials, the two accounts' connection settings, the Chat tab's
// configs (each: one chat block tree) and the Events tab's (each: the channel point redeems and one binding per stream
// event). Only the selected config of each runs, and Root / Redeems / Events are always the selected one's
// (null / empty while a tab has no config: then no message, redeem or alert runs and nothing can be bound)
// the credentials are saved to Config/auth.json by ChatbotSaveManager, the rest to chatbot.json
public class ChatbotComponentModel : ModelBase
{
    // private



    private string _clientId;
    private string _clientSecret;
    private bool _connectOnStartup;
    private bool _botConnectOnStartup;
    private bool _chatOnlyAsBot;
    private bool _isEnabled;
    private bool _isBotEnabled;
    private readonly ConfigSet<ChatConfigModel> _chatConfigs;
    private readonly ConfigSet<EventsConfigModel> _eventsConfigs;
    private readonly ChatHistoryModel _chatHistory; // the last chat messages, not saved
    private readonly ChatCursorModel _chatCursor; // a message picked in it (Chat Cursor dock, Twitch.ChatCursor), not saved



    // public



    // the app registered on dev.twitch.tv, both accounts log in through it (treat the secret like a password)
    [JsonIgnore] public string ClientId => _clientId;
    [JsonIgnore] public string ClientSecret => _clientSecret;

    // saved: whether each account connects when the app starts
    [JsonIgnore] public bool ConnectOnStartup => _connectOnStartup;
    [JsonIgnore] public bool BotConnectOnStartup => _botConnectOnStartup;

    // saved: chat and moderation only ever go out as the bot, failing when it isn't connected (never as the streamer)
    // off: as the bot while it's connected, otherwise as the streamer (for anyone without a bot account)
    [JsonIgnore] public bool ChatOnlyAsBot => _chatOnlyAsBot;

    // this session only (start as the connect on startup setting): whether each account should be connected right now
    [JsonIgnore] public bool IsEnabled => _isEnabled;
    [JsonIgnore] public bool IsBotEnabled => _isBotEnabled;
    [JsonIgnore] public ConfigSet<ChatConfigModel> ChatConfigs => _chatConfigs;
    [JsonIgnore] public ConfigSet<EventsConfigModel> EventsConfigs => _eventsConfigs;
    [JsonIgnore] public BlockSlot? Root => _chatConfigs.Selected?.Root; // the built-in commands, every message is tried here first
    [JsonIgnore] public RedeemList? Redeems => _eventsConfigs.Selected?.Redeems;
    [JsonIgnore] public IReadOnlyList<ChatEventSlot> Events => _eventsConfigs.Selected?.Events ?? []; // in ChatEvents.All order
    [JsonIgnore] public ChatHistoryModel ChatHistory => _chatHistory;
    [JsonIgnore] public ChatCursorModel ChatCursor => _chatCursor;



    // json



    [JsonInclude] [JsonPropertyName("connectOnStartup")]
    private bool JsonConnectOnStartup
    {
        get => _connectOnStartup;
        set => _connectOnStartup = _isEnabled = value;
    }

    [JsonInclude] [JsonPropertyName("botConnectOnStartup")]
    private bool JsonBotConnectOnStartup
    {
        get => _botConnectOnStartup;
        set => _botConnectOnStartup = _isBotEnabled = value;
    }

    [JsonInclude] [JsonPropertyName("chatOnlyAsBot")]
    private bool JsonChatOnlyAsBot
    {
        get => _chatOnlyAsBot;
        set => _chatOnlyAsBot = value;
    }

    [JsonInclude] [JsonPropertyName("chatConfigs")]
    private List<ChatConfigModel> JsonChatConfigs
    {
        get => _chatConfigs.Items.ToList();
        set => _chatConfigs.LoadItems(value);
    }

    [JsonInclude] [JsonPropertyName("chatConfig")]
    private string? JsonChatConfig
    {
        get => _chatConfigs.SelectedName;
        set => _chatConfigs.LoadSelected(value);
    }

    [JsonInclude] [JsonPropertyName("eventsConfigs")]
    private List<EventsConfigModel> JsonEventsConfigs
    {
        get => _eventsConfigs.Items.ToList();
        set => _eventsConfigs.LoadItems(value);
    }

    [JsonInclude] [JsonPropertyName("eventsConfig")]
    private string? JsonEventsConfig
    {
        get => _eventsConfigs.SelectedName;
        set => _eventsConfigs.LoadSelected(value);
    }



    // events



    public event Action? ConnectionChanged; // credentials or enabled changed, or a reconnect was asked for (streamer)
    public event Action? BotConnectionChanged; // the bot was enabled/disabled, or a reconnect was asked for
    public event Action? CredentialsChanged; // client id or secret changed (saved to auth.json)
    public event Action? Changed; // anything else changed (saved to chatbot.json)
    public event Action<NewReward>? CreateRewardRequested; // the background creates it on twitch, then adds its redeem row
    public event Action<IReadOnlyDictionary<string, string>>? ChatMessageReceived; // every chat message, after its tree and event ran (scripts reading chat)



    // constructor



    public ChatbotComponentModel()
    {
        _clientId = "";
        _clientSecret = "";
        _connectOnStartup = false;
        _botConnectOnStartup = false;
        _chatOnlyAsBot = false;
        _isEnabled = false;
        _isBotEnabled = false;
        _chatConfigs = new("chat config", () => new ChatConfigModel());
        _eventsConfigs = new("events config", () => new EventsConfigModel());
        _chatHistory = new();
        _chatCursor = new(_chatHistory);

        _chatConfigs.Changed += OnContentsChanged;
        _eventsConfigs.Changed += OnContentsChanged;
    }



    // connection settings



    public void SetCredentials(string clientId, string clientSecret)
    {
        var id = clientId.Trim();
        var secret = clientSecret.Trim();
        if (id == _clientId && secret == _clientSecret) return;

        _clientId = id;
        _clientSecret = secret;

        CredentialsChanged?.Invoke();
        ConnectionChanged?.Invoke();
    }



    // connect / disconnect the streamer for this session (doesn't forget the login or the credentials)
    public void SetIsEnabled(bool isEnabled)
    {
        if (isEnabled == _isEnabled) return;

        _isEnabled = isEnabled;
        ConnectionChanged?.Invoke();
    }



    // connect / disconnect the bot for this session (doesn't forget its login)
    public void SetIsBotEnabled(bool isEnabled)
    {
        if (isEnabled == _isBotEnabled) return;

        _isBotEnabled = isEnabled;
        BotConnectionChanged?.Invoke();
    }



    // try again now (e.g. after a failed attempt), connecting if it wasn't
    public void Reconnect()
    {
        if (!_isEnabled) SetIsEnabled(true);
        else ConnectionChanged?.Invoke();
    }



    public void ReconnectBot()
    {
        if (!_isBotEnabled) SetIsBotEnabled(true);
        else BotConnectionChanged?.Invoke();
    }



    public void SetConnectOnStartup(bool connectOnStartup)
    {
        if (connectOnStartup == _connectOnStartup) return;

        _connectOnStartup = connectOnStartup;
        Changed?.Invoke();
    }



    public void SetBotConnectOnStartup(bool connectOnStartup)
    {
        if (connectOnStartup == _botConnectOnStartup) return;

        _botConnectOnStartup = connectOnStartup;
        Changed?.Invoke();
    }



    public void SetChatOnlyAsBot(bool chatOnlyAsBot)
    {
        if (chatOnlyAsBot == _chatOnlyAsBot) return;

        _chatOnlyAsBot = chatOnlyAsBot;
        Changed?.Invoke();
    }



    // chat messages



    // a chat message arrived (from twitch, or the test panel): it goes in the chat history, through the chat tree, then
    // to the Chat Message event and whatever is reading chat. True if the tree ran a binding
    public bool ReceiveChatMessage(IReadOnlyDictionary<string, string> parameters)
    {
        _chatHistory.Add(parameters);
        var text = parameters.TryGetValue("message", out var message) ? message : "";
        var ran = TryMatchMessage(new ChatMatchState(text, 0, parameters));
        if (Events.Count > 0) TryRunEvent(ChatEvents.ChatMessage, parameters);
        ChatMessageReceived?.Invoke(parameters);
        return ran;
    }



    // runs a chat message through the chat tree, true once a binding has run
    public bool TryMatchMessage(ChatMatchState state) => Root != null && ChatBlock.TryMatchSlot(Root, state);



    // events and redeems



    // asks for a new channel point reward on twitch (the New redeem panel, or anything else), the chatbot manager creates
    // it as the streamer and adds a redeem row for it. Rewards made this way are the only ones the app can change later
    // (Set Reward Setting): twitch only lets the app that created a reward edit it
    public bool TryRequestCreateReward(string title, string cost, string prompt, bool userInputRequired)
    {
        if (Redeems == null)
        {
            AppLog.WriteError("can't create reward, no events config");
            return false;
        }

        var name = title.Trim();
        if (name == "")
        {
            AppLog.WriteError("reward needs a title");
            return false;
        }

        if (name.Length > 45)
        {
            AppLog.WriteError("reward title over 45 characters");
            return false;
        }

        if (!int.TryParse(cost.Trim(), out var points) || points < 1)
        {
            AppLog.WriteError($"reward cost '{cost.Trim()}' must be 1 or more");
            return false;
        }

        CreateRewardRequested?.Invoke(new NewReward(name, points, prompt.Trim(), userInputRequired));
        return true;
    }



    // runs the binding for a stream event (a ChatEvents key), false if it isn't bound or is disabled (or there's no
    // events config, nothing is bound then)
    public bool TryRunEvent(string key, IReadOnlyDictionary<string, string> parameters)
    {
        if (_eventsConfigs.Selected == null) return false;

        var slot = Events.FirstOrDefault(e => e.Key == key);
        if (slot == null)
        {
            AppLog.WriteError($"unknown event '{key}'");
            return false;
        }

        return slot.Target.TryRun(parameters);
    }



    // command tables: custom commands are rows of a Data table that a Command Table block answers (see
    // CommandTableChatBlock); the API (Commands) changes them, the tree only says where they sit and what's taken



    // what's typed before a command of this table, from where its first Command Table sits in the tree (one after a
    // "!" row: "!"; one at the top: ""), null if no Command Table shows the table
    public string? CommandPrefix(string table)
    {
        if (Root == null) return null;
        var block = BlocksUnder(Root.Block).OfType<CommandTableChatBlock>()
            .FirstOrDefault(b => string.Equals(b.Table.Trim(), table.Trim(), StringComparison.OrdinalIgnoreCase));
        return block == null ? null : CommandPrefix(block);
    }



    // what's typed before a command this block answers, null if it isn't in the tree in use
    public string? CommandPrefix(CommandTableChatBlock block)
    {
        if (Root == null) return null;
        if (LeadsTo(Root.Block, block)) return "";
        return FindPath(target => LeadsTo(target.Child.Block, block)) is { } path ? PathText(path) : null;
    }



    // whether this whole command (e.g. "!quote") is a row of the tree that leads somewhere (a binding, or blocks that
    // continue it, like "!so {target}"): a command of the tree's own, never a custom one
    public bool IsTreeCommand(string command)
    {
        var text = command.Trim();
        return Root != null && text != "" && FindCommandRows(Root.Block, text).Any(row => !row.Target.IsEmpty);
    }




    // describing targets



    // what a bind box is for, e.g. ("Chat command", "!pay {user}"), ("Redeem", "Hydrate"), ("Alert", "Raid"), null if it's not in the chatbot
    public (string Kind, string Text)? Describe(ChatTarget target)
    {
        var steps = FindCommandSteps(target);
        if (steps != null) return ("Chat command", FormatCommand(steps));

        var redeem = Redeems?.Rows.FirstOrDefault(r => r.Target == target);
        if (redeem != null) return ("Redeem", redeem.Title);

        var slot = Events.FirstOrDefault(e => e.Target == target);
        if (slot != null) return ("Alert", slot.Name);

        return null;
    }



    // the steps leading to a target, one per Match Text row (plain text, or a /regex/ as written) or Parameter ({name}),
    // with a space in front where two words meet (see ChatText.Join),
    // e.g. ["!", "pay ", "{user}", " ", "{amount}"], or null if the target isn't in the tree
    public List<string>? FindCommandSteps(ChatTarget target) => FindPath(t => t == target)?.Select(step => step.Text).ToList();



    // the parameters a bind box's binding gets (the editor's Parameters list), null if it's not in the chatbot:
    // a chat command gets the chat ones, rest, and whatever the Parse Parameter blocks and regex groups on its path capture
    public IReadOnlyList<ParameterInfo>? FindParameters(ChatTarget target)
    {
        if (FindPath(t => t == target) is { } path)
        {
            var captured = path.SelectMany(step => step.Captured).ToList();
            var builtIn = ChatEvents.Chat.Append(ChatEvents.Rest).Where(p => captured.All(c => c.Name != p.Name));
            return [.. captured, .. builtIn]; // a capture with a built-in name replaces it, like it does when matching
        }

        if (Redeems?.Rows.Any(r => r.Target == target) == true) return ChatEvents.Redeem;

        var slot = Events.FirstOrDefault(e => e.Target == target);
        return slot == null ? null : ChatEvents.Parameters(slot.Key);
    }



    // every binding in the chat and events configs in use (chat commands, redeems, stream events), e.g. for a script
    // finding one by label
    public IEnumerable<BindableModel> BindablesInUse()
    {
        var found = new List<BindableModel>();
        FindPath(target =>
        {
            if (target.Bindable != null) found.Add(target.Bindable);
            return false; // keep going: every target is visited
        });

        found.AddRange((Redeems?.Rows ?? []).Select(row => row.Target.Bindable).OfType<BindableModel>());
        found.AddRange(Events.Select(slot => slot.Target.Bindable).OfType<BindableModel>());
        return found;
    }



    // the steps run together (spaces are never implied), e.g. "!pay {user} {amount}"
    public static string FormatCommand(IEnumerable<string> steps) => string.Concat(steps);



    // helpers



    private void OnContentsChanged() => Changed?.Invoke();



    // a chat block and every one under it, in tree order
    private static IEnumerable<BlockModel> BlocksUnder(BlockModel? block)
    {
        if (block == null) yield break;
        yield return block;

        IEnumerable<BlockModel?> next = block is TryAllChatBlock tryAll ? tryAll.Children.Blocks : TargetsOf(block).Select(t => t.Child.Block);
        foreach (var child in next)
            foreach (var inner in BlocksUnder(child)) yield return inner;
    }



    // the bind boxes right under a chat block (its rows', its own, or its children's), not deeper
    private static IEnumerable<ChatTarget> TargetsOf(BlockModel block) => block switch
    {
        MatchTextChatBlock match => match.Rows.Rows.Select(row => row.Target),
        FilterChatBlock filter => [filter.Target],
        ParameterChatBlock parameter => [parameter.Target],
        TryAllChatBlock tryAll => tryAll.Children.Blocks.SelectMany(TargetsOf),
        _ => [],
    };



    // the rows a command's whole text leads to, in tree order: walks down plain text rows like matching does (case
    // ignored, e.g. "!lurk" through a "!" row into the block after it, then its "lurk" row; "lu" isn't a prefix of
    // "lurk", it would cut the word in half), through // rows (they match nothing), filters and Try All. Other /regex/
    // rows and Parse Parameters are never walked into
    private static IEnumerable<MatchTextRow> FindCommandRows(BlockModel? block, string command)
    {
        switch (block)
        {
            case MatchTextChatBlock match:
                foreach (var row in match.Rows.Rows.ToArray())
                {
                    if (row.IsRegex)
                    {
                        if (ChatText.TryGetRegex(row.Pattern, out var body) && body == "")
                            foreach (var found in FindCommandRows(row.Target.Child.Block, command)) yield return found;
                        continue;
                    }

                    var text = row.Pattern.Trim();
                    if (text == "") continue;
                    if (string.Equals(text, command, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return row;
                        continue;
                    }

                    if (!command.StartsWith(text, StringComparison.OrdinalIgnoreCase) || !ChatText.EndsCleanly(command, text.Length, text)) continue;
                    foreach (var found in FindCommandRows(row.Target.Child.Block, command[text.Length..])) yield return found;
                }
                break;

            case FilterChatBlock filter:
                foreach (var found in FindCommandRows(filter.Target.Child.Block, command)) yield return found;
                break;

            case TryAllChatBlock tryAll:
                foreach (var child in tryAll.Children.Blocks.ToArray())
                    foreach (var found in FindCommandRows(child, command)) yield return found;
                break;
        }
    }



    // whether a block is this one, or reaches it without matching any text (through filters and Try All)
    private static bool LeadsTo(BlockModel? block, BlockModel target) => block switch
    {
        null => false,
        _ when block == target => true,
        FilterChatBlock filter => LeadsTo(filter.Target.Child.Block, target),
        TryAllChatBlock tryAll => tryAll.Children.Blocks.Any(child => LeadsTo(child, target)),
        _ => false,
    };




    // one step on the way down to a bind box: its text in the command, and the parameters it captures
    private sealed record PathStep(string Text, IReadOnlyList<ParameterInfo> Captured);



    private static string PathText(List<PathStep> path) => string.Concat(path.Select(step => step.Text));



    // the steps down to the first target isEnd says yes to
    private List<PathStep>? FindPath(Func<ChatTarget, bool> isEnd)
    {
        var path = new List<PathStep>();
        return FindPath(Root?.Block, isEnd, path) ? path : null;
    }



    private static bool FindPath(BlockModel? block, Func<ChatTarget, bool> isEnd, List<PathStep> path)
    {
        switch (block)
        {
            case MatchTextChatBlock match:
                foreach (var row in match.Rows.Rows)
                {
                    // a /regex/ shows as written (// adds nothing) and its named groups are captured, plain text joins
                    // the words before it with a space, like matching does
                    List<ParameterInfo> groups = [];
                    string text;
                    if (ChatText.TryGetRegex(row.Pattern, out var body))
                    {
                        text = body == "" ? "" : row.Pattern.Trim();
                        groups = ChatPattern.GroupNames(body)
                            .Select(g => new ParameterInfo(g, ValueKind.Text, $"captured by the (?<{g}>...) group in '{row.Pattern.Trim()}'"))
                            .ToList();
                    }
                    else text = ChatText.Join(PathText(path), row.Pattern.Trim());

                    if (FindPath(new(text, groups), row.Target, isEnd, path)) return true;
                }
                break;

            case FilterChatBlock filter:
                if (FindPath(null, filter.Target, isEnd, path)) return true; // matches no text, so it adds no step
                break;

            case TryAllChatBlock tryAll:
                foreach (var child in tryAll.Children.Blocks) // each starts where the Try All is, so it adds no step
                    if (FindPath(child, isEnd, path)) return true;
                break;

            case ParameterChatBlock parameter:
                var name = parameter.ParameterName.Trim();
                List<ParameterInfo> captured = name == "" ? []
                    : [new(name, ValueKind.Text, $"captured by the Parse Parameter block ({parameter.Reads.ToLowerInvariant()})")];

                // after a word it reads past the space, so the command shows "!addcom {command} {content}"
                var shown = ChatText.Join(PathText(path), $"{{{(name == "" ? "?" : name)}}}");

                if (FindPath(new(shown, captured), parameter.Target, isEnd, path)) return true;
                break;
        }

        return false;
    }



    // a null step (a filter like Has Permission) goes through without adding anything to the path
    private static bool FindPath(PathStep? step, ChatTarget current, Func<ChatTarget, bool> isEnd, List<PathStep> path)
    {
        if (step != null) path.Add(step);
        if (isEnd(current) || FindPath(current.Child.Block, isEnd, path)) return true;

        if (step != null) path.RemoveAt(path.Count - 1);
        return false;
    }



    // disposal



    public override void Dispose()
    {
        _chatConfigs.Changed -= OnContentsChanged;
        _eventsConfigs.Changed -= OnContentsChanged;

        _chatConfigs.Dispose();
        _eventsConfigs.Dispose();
    }
}
