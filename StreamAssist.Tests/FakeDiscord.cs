using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using StreamAssist.Components.Discord.Background;

namespace StreamAssist.Tests;



// a pretend Discord for the tests: the Discord app's local pipe (one connection at a time, its own pipe name) answering
// the commands DiscordManager sends, and on a free local port the token endpoint and two webhooks (/webhook posts,
// /gone is a deleted one). AUTHORIZE waits for Approve(), like the real popup waits for a click
public sealed class FakeDiscord : IDisposable
{
    public const string GoodRefreshToken = "good-refresh";

    private readonly string _pipeName;
    private readonly HttpListener _listener;
    private readonly string _oldTokenUrl;
    private readonly CancellationTokenSource _stop;
    private NamedPipeServerStream? _pipe;
    private TaskCompletionSource<bool> _approved;
    private int _tokens;

    public string Token = ""; // the access token it accepts right now
    public int Refreshes; // refresh token grants so far
    public bool Deaf;
    public bool Mute;
    public int Authorizes; // AUTHORIZE commands so far
    public JsonNode? AuthorizeArgs;
    public string TokenForm = ""; // the last code exchange's form
    public readonly List<string> Posts = []; // each webhook post's body

    public string PipeName => _pipeName;
    public string WebhookUrl { get; }
    public string GoneWebhookUrl { get; }



    public FakeDiscord()
    {
        _pipeName = $"test-discord-{Guid.NewGuid():N}";
        _stop = new CancellationTokenSource();
        _approved = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://localhost:{port}/");
        _listener.Start();
        _ = ServeHttpAsync();
        _ = ServePipeAsync();

        WebhookUrl = $"http://localhost:{port}/webhook";
        GoneWebhookUrl = $"http://localhost:{port}/gone";
        _oldTokenUrl = DiscordApi.TokenUrl;
        DiscordApi.TokenUrl = $"http://localhost:{port}/token";
    }



    // the user pressing Authorize in discord's popup
    public void Approve() => _approved.TrySetResult(true);



    // discord quitting: the pipe closes under the app
    public void CloseClient() => _pipe?.Dispose();



    // the pipe



    private async Task ServePipeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream($"{_pipeName}-0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            try
            {
                await pipe.WaitForConnectionAsync(_stop.Token);
                _pipe = pipe;
                await ServeClientAsync(pipe);
            }
            catch (Exception)
            {
                // the client left, or the fake is closing
            }
            finally
            {
                pipe.Dispose();
            }
        }
    }



    private async Task ServeClientAsync(Stream pipe)
    {
        var (_, hello) = await ReadAsync(pipe);
        if (hello!["client_id"]!.GetValue<string>() == "bad")
        {
            await WriteAsync(pipe, 2, new JsonObject { ["code"] = 4000, ["message"] = "Invalid Client ID" });
            return;
        }
        await WriteAsync(pipe, 1, new JsonObject { ["cmd"] = "DISPATCH", ["evt"] = "READY", ["data"] = new JsonObject { ["v"] = 1 } });

        while (true)
        {
            var (op, frame) = await ReadAsync(pipe);
            if (op != 1) continue;

            var command = frame!["cmd"]!.GetValue<string>();
            var args = frame["args"]!;
            JsonNode? data;
            var error = false;
            switch (command)
            {
                case "AUTHORIZE":
                    Interlocked.Increment(ref Authorizes);
                    AuthorizeArgs = args.DeepClone();
                    await _approved.Task.WaitAsync(_stop.Token);
                    _approved = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    data = new JsonObject { ["code"] = "the-code" };
                    break;
                case "AUTHENTICATE":
                    error = args["access_token"]!.GetValue<string>() != Token;
                    data = error ? new JsonObject { ["code"] = 4009, ["message"] = "Invalid access token" }
                        : new JsonObject { ["user"] = new JsonObject { ["username"] = "budder", ["global_name"] = "Budder" } };
                    break;
                case "GET_VOICE_SETTINGS":
                    data = new JsonObject { ["deaf"] = Deaf, ["mute"] = Mute };
                    break;
                case "SET_VOICE_SETTINGS":
                    if (args["deaf"] is { } deaf) Deaf = deaf.GetValue<bool>();
                    if (args["mute"] is { } mute) Mute = mute.GetValue<bool>();
                    data = new JsonObject { ["deaf"] = Deaf, ["mute"] = Mute };
                    break;
                default:
                    error = true;
                    data = new JsonObject { ["code"] = 4000, ["message"] = "Unknown command" };
                    break;
            }

            var reply = new JsonObject { ["cmd"] = command, ["data"] = data, ["nonce"] = frame["nonce"]!.GetValue<string>() };
            if (error) reply["evt"] = "ERROR";
            await WriteAsync(pipe, 1, reply);
        }
    }



    private static async Task<(int Op, JsonNode? Payload)> ReadAsync(Stream pipe)
    {
        var header = new byte[8];
        await pipe.ReadExactlyAsync(header);
        var body = new byte[BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4))];
        await pipe.ReadExactlyAsync(body);
        return (BinaryPrimitives.ReadInt32LittleEndian(header), JsonNode.Parse(body));
    }



    private static async Task WriteAsync(Stream pipe, int op, JsonNode payload)
    {
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header, op);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), body.Length);
        await pipe.WriteAsync(header);
        await pipe.WriteAsync(body);
        await pipe.FlushAsync();
    }



    // http



    private async Task ServeHttpAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); }
            catch { return; }

            var request = context.Request;
            var body = new StreamReader(request.InputStream).ReadToEnd();
            switch (request.Url!.AbsolutePath)
            {
                case "/token":
                    var form = System.Web.HttpUtility.ParseQueryString(body);
                    var exchange = form["grant_type"] == "authorization_code";
                    if (exchange) TokenForm = body;
                    var good = form["client_secret"] == "secret" && (exchange ? form["code"] == "the-code" : form["refresh_token"] == GoodRefreshToken);
                    if (!good)
                    {
                        Reply(context, 400, new JsonObject { ["error"] = form["client_secret"] == "secret" ? "invalid_grant" : "invalid_client" });
                        break;
                    }
                    Token = $"token-{++_tokens}";
                    if (!exchange) Interlocked.Increment(ref Refreshes);
                    Reply(context, 200, new JsonObject { ["access_token"] = Token, ["refresh_token"] = GoodRefreshToken, ["expires_in"] = 604800 });
                    break;
                case "/webhook":
                    lock (Posts) Posts.Add(body);
                    context.Response.StatusCode = 204;
                    context.Response.Close();
                    break;
                default:
                    Reply(context, 404, new JsonObject { ["message"] = "Unknown Webhook", ["code"] = 10015 });
                    break;
            }
        }
    }



    private static void Reply(HttpListenerContext context, int status, JsonNode body)
    {
        var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        context.Response.OutputStream.Write(bytes);
        context.Response.Close();
    }



    public void Dispose()
    {
        DiscordApi.TokenUrl = _oldTokenUrl;
        _stop.Cancel();
        _pipe?.Dispose();
        _listener.Stop();
        _listener.Close();
    }
}



public sealed class MemoryDiscordLoginStore : DiscordLoginStore
{
    public DiscordLoginData Login = new();

    public override bool IsReadable => true;

    public override DiscordLoginData Load() => Login;

    public override void Save(DiscordLoginData login) => Login = login;
}
