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
    private string _commandError;
    private readonly ConfigSet<ChatConfigModel> _chatConfigs;
    private readonly ConfigSet<EventsConfigModel> _eventsConfigs;
    private readonly ChatHistoryModel _chatHistory; // the last chat messages, not saved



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
        _commandError = "";
        _chatConfigs = new("chat config", () => new ChatConfigModel());
        _eventsConfigs = new("events config", () => new EventsConfigModel());
        _chatHistory = new();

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



    // editable commands (what chat's !addcom / !editcom / !delcom change)
    // commands are found by walking the whole tree's literal rows (see FindCommandPlaces), but only ones inside an
    // Editable Commands block can be changed, and only whole commands: a row whose text completes the command and that
    // runs a binding (never one that leads into more blocks). logErrors is false when chat asked, so chatters can't
    // fill the console, and failure says why (so chat can be told instead)



    // why the last add / edit / delete was refused, e.g. "can't add !hi, already exists" (for one asked not to log it)
    [JsonIgnore] public string CommandError => _commandError;



    public bool TryAddCommand(string command, string response, bool logErrors = true) => TryAddCommand(command, response, out _, logErrors);
    public bool TryEditCommand(string command, string response, bool logErrors = true) => TryEditCommand(command, response, out _, logErrors);
    public bool TryDeleteCommand(string command, bool logErrors = true) => TryDeleteCommand(command, out _, logErrors);



    // adds a row that replies with the response to the first Editable Commands block it fits, e.g. ("!hello", "hi there")
    // adds hello to one after a "!" row, or !hello to one with no prefix (plain text rows match whole words, so it doesn't
    // run for !helloworld). It mustn't already be a command anywhere in the tree
    public bool TryAddCommand(string command, string response, out CommandFailure failure, bool logErrors = true)
    {
        if (!TryCheckCommand(command, "add", logErrors, out failure, out var name)) return false;

        var text = response.Trim();
        if (text == "") return Refuse(logErrors, out failure, CommandFailure.Invalid, $"can't add {name}, no response");

        var places = FindCommandPlaces(Root!.Block, name, false).ToList();
        if (places.Any(p => p.Row != null && !p.Row.Target.IsEmpty))
            return Refuse(logErrors, out failure, CommandFailure.AlreadyExists, $"can't add {name}, already exists");

        // a row with just the command typed in gets the binding, otherwise a new row goes where the walk stopped
        if (places.FirstOrDefault(p => p.Editable) is not { } place)
            return Refuse(logErrors, out failure, CommandFailure.NoPlace, $"can't add {name}, no Editable Commands block fits it");

        var send = new SendChatMessageAction(); // commands answer the message that asked
        send.Message.SetText(text);
        var bindable = new BindableModel();
        bindable.TryAddBlock(send);

        (place.Row ?? place.Block.Rows.AddRow(place.Remaining)).Target.TryBind(bindable);
        return true;
    }



    // changes what a command replies, only if all it does is send one typed message (anything more is edited in the app)
    public bool TryEditCommand(string command, string response, out CommandFailure failure, bool logErrors = true)
    {
        if (!TryCheckCommand(command, "edit", logErrors, out failure, out var name)) return false;

        var text = response.Trim();
        if (text == "") return Refuse(logErrors, out failure, CommandFailure.Invalid, $"can't edit {name}, no response");

        if (!TryFindEditableRow(name, "edit", logErrors, out failure, out _, out var row)) return false;

        if (row.Target.Bindable!.Root.Blocks is not [SendChatMessageAction send] || send.Message.BlockSlot.Block != null)
            return Refuse(logErrors, out failure, CommandFailure.NotSimple, $"can't edit {name}, not just a message");

        send.Message.SetText(text);
        return true;
    }



    public bool TryDeleteCommand(string command, out CommandFailure failure, bool logErrors = true)
    {
        if (!TryCheckCommand(command, "delete", logErrors, out failure, out var name)) return false;
        if (!TryFindEditableRow(name, "delete", logErrors, out failure, out var block, out var row)) return false;

        block.Rows.RemoveRow(row);
        return true;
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



    private bool Refuse(bool logErrors, out CommandFailure failure, CommandFailure reason, string message)
    {
        _commandError = message;
        if (logErrors) AppLog.WriteError(message);
        failure = reason;
        return false;
    }



    // the command trimmed (one word, the whole command, e.g. "!hello"), refused without a chat config
    private bool TryCheckCommand(string command, string verb, bool logErrors, out CommandFailure failure, out string name)
    {
        name = command.Trim();

        if (Root == null) return Refuse(logErrors, out failure, CommandFailure.Invalid, $"can't {verb} {name}, no chat config");
        if (name == "") return Refuse(logErrors, out failure, CommandFailure.Invalid, $"can't {verb} command, no name");
        if (name.Any(char.IsWhiteSpace)) return Refuse(logErrors, out failure, CommandFailure.Invalid, $"can't {verb} {name}, must be one word");
        if (ChatText.TryGetRegex(name, out _)) return Refuse(logErrors, out failure, CommandFailure.Invalid, $"can't {verb} {name}, slashes make it a regex");

        failure = CommandFailure.None;
        return true;
    }



    // the command's row (and the Match Text it's in): the first one in the tree, which has to run a binding (a row that
    // leads into more blocks isn't one command, so it counts as not found) and be inside an Editable Commands block
    private bool TryFindEditableRow(string name, string verb, bool logErrors, out CommandFailure failure,
        out MatchTextChatBlock block, out MatchTextRow row)
    {
        var place = FindCommandPlaces(Root!.Block, name, false).FirstOrDefault(p => p.Row != null && !p.Row.Target.IsEmpty);
        block = place?.Block!;
        row = place?.Row!;
        if (place == null)
            return Refuse(logErrors, out failure, CommandFailure.NotFound, $"can't {verb} {name}, not found");
        if (row.Target.Bindable == null)
            return Refuse(logErrors, out failure, CommandFailure.NotFound, $"can't {verb} {name}, not a single command");
        if (!place.Editable)
            return Refuse(logErrors, out failure, CommandFailure.NotEditable, $"can't {verb} {name}, not in an Editable Commands block");

        failure = CommandFailure.None;
        return true;
    }



    // where a command's text leads in the tree, in tree order: a row that is the whole command (Row), or, inside an
    // Editable Commands block, a Match Text the walk reached with nothing more for it (Row null: adding it goes there,
    // as Remaining, e.g. "hello" after a "!" row). Deeper places come before the Match Text they're under.
    // Walks down plain text rows like matching does (case ignored, e.g. "!lurk" through a "!" row into the block after
    // it, then its "lurk" row; "lu" isn't a prefix of "lurk", it would cut the word in half), through // rows (they
    // match nothing), filters and Try All. Other /regex/ rows and Parse Parameters are never walked into
    private sealed record CommandPlace(MatchTextChatBlock Block, string Remaining, MatchTextRow? Row, bool Editable);



    private static IEnumerable<CommandPlace> FindCommandPlaces(BlockModel? block, string command, bool editable)
    {
        switch (block)
        {
            case MatchTextChatBlock match:
                var inside = editable || match is EditableCommandsChatBlock;
                foreach (var row in match.Rows.Rows.ToArray())
                {
                    if (row.IsRegex)
                    {
                        if (ChatText.TryGetRegex(row.Pattern, out var body) && body == "")
                            foreach (var place in FindCommandPlaces(row.Target.Child.Block, command, inside)) yield return place;
                        continue;
                    }

                    var text = row.Pattern.Trim();
                    if (text == "") continue;
                    if (string.Equals(text, command, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return new(match, command, row, inside);
                        continue;
                    }

                    if (!command.StartsWith(text, StringComparison.OrdinalIgnoreCase) || !ChatText.EndsCleanly(command, text.Length, text)) continue;
                    foreach (var place in FindCommandPlaces(row.Target.Child.Block, command[text.Length..], inside)) yield return place;
                }

                if (inside) yield return new(match, command, null, true);
                break;

            case FilterChatBlock filter:
                foreach (var place in FindCommandPlaces(filter.Target.Child.Block, command, editable)) yield return place;
                break;

            case TryAllChatBlock tryAll:
                foreach (var child in tryAll.Children.Blocks.ToArray())
                    foreach (var place in FindCommandPlaces(child, command, editable)) yield return place;
                break;
        }
    }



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
