using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StreamAssist.Components.Discord.Background;



// discord answered a command with an error (e.g. "Invalid Client ID", the login was refused)
public class DiscordRpcException(string message) : Exception(message);



// one connection to the Discord app open on this computer (its local "RPC" server, no Discord library is used): a named
// pipe, discord-ipc-0 to -9 (the first Discord that's open), carrying frames of [opcode, length, json]. Commands are
// sent with a nonce and their answer comes back with the same one; discord's pings are answered here. Reading runs on a
// background thread until discord closes the pipe (or this is disposed), then every waiting command fails and Closed
// is raised once
public sealed class DiscordIpcClient : IDisposable
{
    // private



    private const int Handshake = 0;
    private const int Frame = 1;
    private const int Close = 2;
    private const int Ping = 3;
    private const int Pong = 4;

    private readonly NamedPipeClientStream _pipe;
    private readonly SemaphoreSlim _writeLock; // a pong from the reader mustn't land in the middle of a command
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _waiting;
    private int _closed;



    // events



    public event Action<DiscordIpcClient>? Closed; // on the reading thread



    // constructor



    private DiscordIpcClient(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
        _writeLock = new SemaphoreSlim(1, 1);
        _waiting = new();
        _closed = 0;
    }



    // public api



    // opens the first pipe discord answers on and says hello as the app with this client id. pipeName: "discord-ipc"
    // (the tests use their own)
    public static async Task<DiscordIpcClient> ConnectAsync(string pipeName, string clientId, CancellationToken ct)
    {
        NamedPipeClientStream? pipe = null;
        for (int i = 0; i < 10 && pipe == null; i++)
        {
            var attempt = new NamedPipeClientStream(".", $"{pipeName}-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await attempt.ConnectAsync(200, ct);
                pipe = attempt;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                attempt.Dispose();
            }
        }
        if (pipe == null) throw new Exception("discord isn't open");

        var client = new DiscordIpcClient(pipe);
        try
        {
            await client.WriteAsync(Handshake, new JsonObject { ["v"] = 1, ["client_id"] = clientId }, ct);

            // READY, or a close saying why not (e.g. an unknown client id)
            var (op, ready) = await client.ReadAsync(ct);
            if (op == Close) throw new DiscordRpcException(MessageOf(ready, "discord refused the connection"));
            if (op != Frame || ready.TryGetProperty("evt", out var evt) == false || evt.GetString() != "READY") throw new Exception("discord didn't answer");
        }
        catch
        {
            client.Dispose();
            throw;
        }

        _ = Task.Run(client.ReadLoopAsync, CancellationToken.None);
        return client;
    }



    // sends a command and waits for its answer's data; an error answer throws DiscordRpcException, the pipe closing
    // throws IOException. AUTHORIZE waits until the user answers discord's popup
    public async Task<JsonElement> SendAsync(string command, JsonObject args, CancellationToken ct)
    {
        var nonce = Guid.NewGuid().ToString("N");
        var answer = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[nonce] = answer;
        try
        {
            if (Volatile.Read(ref _closed) == 1) throw new IOException("discord closed");
            await WriteAsync(Frame, new JsonObject { ["cmd"] = command, ["args"] = args, ["nonce"] = nonce }, ct);

            using (ct.Register(() => answer.TrySetCanceled(ct)))
            {
                var reply = await answer.Task;
                var data = reply.TryGetProperty("data", out var d) ? d : default;
                if (reply.TryGetProperty("evt", out var evt) && evt.GetString() == "ERROR") throw new DiscordRpcException(MessageOf(data, "discord refused it"));
                return data;
            }
        }
        finally
        {
            _waiting.TryRemove(nonce, out _);
        }
    }



    // reading



    private async Task ReadLoopAsync()
    {
        try
        {
            while (true)
            {
                var (op, payload) = await ReadAsync(CancellationToken.None);
                if (op == Close) break;
                if (op == Ping)
                {
                    await WriteAsync(Pong, JsonNode.Parse(payload.GetRawText())!, CancellationToken.None);
                    continue;
                }
                if (op == Frame && payload.TryGetProperty("nonce", out var nonce) && nonce.ValueKind == JsonValueKind.String
                    && _waiting.TryGetValue(nonce.GetString()!, out var answer))
                    answer.TrySetResult(payload);
            }
        }
        catch (Exception)
        {
            // the pipe broke or was disposed: same as discord closing it
        }

        OnClosed();
    }



    private async Task<(int Op, JsonElement Payload)> ReadAsync(CancellationToken ct)
    {
        var header = new byte[8];
        await _pipe.ReadExactlyAsync(header, ct);
        var op = BinaryPrimitives.ReadInt32LittleEndian(header);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        if (length < 0 || length > 16 * 1024 * 1024) throw new IOException("discord sent something unreadable");

        var body = new byte[length];
        await _pipe.ReadExactlyAsync(body, ct);
        return (op, length == 0 ? default : JsonDocument.Parse(body).RootElement.Clone());
    }



    private async Task WriteAsync(int op, JsonNode payload, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, op);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), body.Length);
        body.CopyTo(frame, 8);

        await _writeLock.WaitAsync(ct);
        try
        {
            await _pipe.WriteAsync(frame, ct);
            await _pipe.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }



    // helpers



    private void OnClosed()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1) return;

        foreach (var answer in _waiting.Values) answer.TrySetException(new IOException("discord closed"));
        Closed?.Invoke(this);
    }



    private static string MessageOf(JsonElement data, string fallback) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty("message", out var message) && message.GetString() is { Length: > 0 } text ? text : fallback;



    // disposal



    // closing the pipe ends the reader, which fails whatever is still waiting; Closed isn't raised for this
    public void Dispose()
    {
        Closed = null;
        _pipe.Dispose();
        OnClosed();
    }
}
