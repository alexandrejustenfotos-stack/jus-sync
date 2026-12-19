using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using JusSync.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JusSync.Remote;

public sealed class RemoteHost : IAsyncDisposable
{
    private const string CookieName = "JusSyncSession";
    private readonly LocalAddress address;
    private readonly Func<bool> networkAllowed;
    private readonly Func<ControlState> currentState;
    private readonly Func<ControlCommand, CancellationToken, Task<CommandResult>> dispatch;
    private readonly Pairings pairings;
    private readonly ConcurrentDictionary<Guid, Channel<byte[]>> sockets = new();
    private WebApplication? app;
    private CancellationTokenSource? monitoring;
    private Task? monitorTask;
    private string origin = "";
    private string authority = "";
    private int valid = 1;
    private bool allowLoopbackForTest;
    public const int PortFirst = 48291;
    public const int PortLast = 48322;

    public RemoteHost(LocalAddress address, Func<bool> networkAllowed, Func<ControlState> currentState,
        Func<ControlCommand, CancellationToken, Task<CommandResult>> dispatch, TimeProvider? time = null)
    {
        this.address = address;
        this.networkAllowed = networkAllowed;
        this.currentState = currentState;
        this.dispatch = dispatch;
        pairings = new(time ?? TimeProvider.System);
    }

    public bool Valid => Volatile.Read(ref valid) != 0;
    public InvitationInfo Invite() => Valid && !string.IsNullOrEmpty(origin)
        ? pairings.NewInvite(origin)
        : throw new InvalidOperationException("O Wi-Fi privado mudou. Ative o controle novamente.");

    public PhoneInfo[] Phones => pairings.Snapshot();
    public void Revoke(string id) => pairings.Revoke(id);

    public async Task StartAsync(bool ephemeralForTests = false)
    {
        if (!networkAllowed()) throw new InvalidOperationException("Conecte o notebook a um Wi-Fi com perfil Privado.");
        allowLoopbackForTest = ephemeralForTests && IPAddress.IsLoopback(address.Ip);
        int[] ports = ephemeralForTests ? [0] : Enumerable.Range(PortFirst, PortLast - PortFirst + 1).ToArray();
        foreach (int port in ports)
        {
            var candidate = Build(port);
            try
            {
                await candidate.StartAsync().ConfigureAwait(false);
                var feature = candidate.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
                origin = feature.Addresses.Single();
                authority = new Uri(origin).Authority;
                app = candidate;
                monitoring = new CancellationTokenSource();
                monitorTask = WatchNetwork(monitoring.Token);
                return;
            }
            catch (IOException)
            {
                await candidate.DisposeAsync().ConfigureAwait(false);
            }
        }
        throw new IOException("Nenhuma porta local livre para o controle remoto.");
    }

    private WebApplication Build(int port)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ApplicationName = typeof(RemoteHost).Assembly.GetName().Name });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = 2048;
            options.Limits.MaxConcurrentConnections = 20;
            options.Limits.MaxConcurrentUpgradedConnections = 12;
            options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(8);
            options.Listen(address.Ip, port);
        });
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
        var site = builder.Build();
        site.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        site.Use(async (ctx, next) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (authority.Length == 0 || !Valid || !address.InSubnet(ctx.Connection.RemoteIpAddress) ||
                (!allowLoopbackForTest && !LocalAddress.IsPrivate(ctx.Connection.RemoteIpAddress!)) ||
                ctx.Connection.LocalIpAddress?.Equals(address.Ip) != true ||
                !string.Equals(ctx.Request.Host.Value, authority, StringComparison.Ordinal))
            {
                ctx.Response.StatusCode = 403;
                return;
            }
            ctx.Response.Headers["Content-Security-Policy"] =
                $"default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self' ws://{authority}; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'";
            await next(ctx);
        });
        site.MapGet("/", () => Asset("index.html", "text/html; charset=utf-8"));
        site.MapGet("/style.css", () => Asset("style.css", "text/css; charset=utf-8"));
        site.MapGet("/control.js", () => Asset("control.js", "text/javascript; charset=utf-8"));
        site.MapGet("/connection", () => Results.Json(new { app = "JusSync", protocol = 2 }));
        site.MapPost("/pair", (Func<HttpContext, Task<IResult>>)Pair);
        site.MapGet("/state", (Func<HttpContext, IResult>)ReadState);
        site.MapPost("/command", (Func<HttpContext, Task<IResult>>)PostCommand);
        site.MapGet("/ws", Connect);
        return site;
    }

    private static IResult Asset(string name, string contentType) =>
        Results.Stream(typeof(RemoteHost).Assembly.GetManifestResourceStream($"JusSync.Remote.Web.{name}")!, contentType);

    private bool SameOrigin(HttpContext context) =>
        string.Equals(context.Request.Headers.Origin.ToString(), origin, StringComparison.Ordinal);

    private async Task<IResult> Pair(HttpContext context)
    {
        if (!SameOrigin(context) || !context.Request.HasJsonContentType()) return Results.StatusCode(403);
        PairRequest? request;
        try { request = await context.Request.ReadFromJsonAsync<PairRequest>(Protocol.Json); }
        catch (JsonException) { return Results.BadRequest(); }
        if (request is null) return Results.BadRequest();
        var phone = pairings.Pair(request, context.Connection.RemoteIpAddress!);
        if (phone is null)
            return Results.Json(new { error = "PIN incorreto, QR vencido ou limite de celulares atingido. Confira o PIN ou gere um QR novo no notebook." }, statusCode: 403);

        context.Response.Cookies.Append(CookieName, phone.Secret, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", Expires = phone.Expires,
            MaxAge = TimeSpan.FromHours(2), IsEssential = true
        });
        return Results.Ok(new { phone.Expires });
    }

    private Pairings.Phone? Authenticate(HttpContext context) =>
        pairings.Authenticate(context.Request.Cookies[CookieName], context.Connection.RemoteIpAddress!);

    private IResult ReadState(HttpContext context)
    {
        var phone = Authenticate(context);
        if (phone == null) return Results.Unauthorized();
        pairings.MarkPolling(phone);
        return Results.Json(currentState(), Protocol.Json);
    }

    private async Task<IResult> PostCommand(HttpContext context)
    {
        if (!SameOrigin(context) || !context.Request.HasJsonContentType()) return Results.StatusCode(403);
        var phone = Authenticate(context);
        if (phone == null) return Results.Unauthorized();
        if (!phone.AcceptCommand()) return Results.StatusCode(429);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(phone.Revoked.Token, context.RequestAborted);
        ControlCommand? command;
        try { command = await context.Request.ReadFromJsonAsync<ControlCommand>(Protocol.Json, cancellation.Token); }
        catch (JsonException) { return Results.BadRequest(); }
        var result = await Dispatch(command, cancellation.Token);
        if (result.Ok) Publish(currentState());
        return Results.Json(new { result, state = currentState() }, Protocol.Json);
    }

    private async Task Connect(HttpContext context)
    {
        if (!SameOrigin(context) || !context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = 403;
            return;
        }
        var phone = Authenticate(context);
        if (phone == null)
        {
            context.Response.StatusCode = 401;
            return;
        }
        if (Interlocked.Increment(ref phone.Connections) > 3)
        {
            Interlocked.Decrement(ref phone.Connections);
            context.Response.StatusCode = 429;
            return;
        }

        Guid id = Guid.NewGuid();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(phone.Revoked.Token, context.RequestAborted);
        var queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(16) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
        try
        {
            using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
            sockets[id] = queue;
            queue.Writer.TryWrite(StateMessage(currentState()));
            Task send = WriteMessages(socket, queue, cancellation.Token);
            Task receive = ReadCommands(socket, queue, phone, cancellation.Token);
            await Task.WhenAny(send, receive);
            cancellation.Cancel();
            try { await Task.WhenAll(send, receive); }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException) { }
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var closing = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Sessão encerrada", closing.Token); }
                catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
            }
        }
        finally
        {
            sockets.TryRemove(id, out _);
            Interlocked.Decrement(ref phone.Connections);
        }
    }

    private static async Task WriteMessages(WebSocket socket, Channel<byte[]> queue, CancellationToken token)
    {
        await foreach (byte[] message in queue.Reader.ReadAllAsync(token))
            await socket.SendAsync(new ArraySegment<byte>(message), WebSocketMessageType.Text, true, token);
    }

    private async Task ReadCommands(WebSocket socket, Channel<byte[]> queue, Pairings.Phone phone, CancellationToken token)
    {
        var buffer = new byte[2048];
        while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            int length = 0;
            WebSocketReceiveResult part;
            do
            {
                part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), token);
                length += part.Count;
                if (part.MessageType != WebSocketMessageType.Text || (length == buffer.Length && !part.EndOfMessage))
                    return;
            } while (!part.EndOfMessage);

            if (!phone.AcceptCommand()) return;
            CommandResult result;
            try
            {
                var request = JsonSerializer.Deserialize<ControlCommand>(buffer.AsSpan(0, length), Protocol.Json);
                if (token.IsCancellationRequested) return;
                result = await Dispatch(request, token);
            }
            catch (JsonException) { result = new(false, "Comando inválido."); }
            queue.Writer.TryWrite(JsonSerializer.SerializeToUtf8Bytes(new { type = "ack", result }, Protocol.Json));
            if (result.Ok) Publish(currentState());
        }
    }

    private Task<CommandResult> Dispatch(ControlCommand? command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return command is null ? Task.FromResult(new CommandResult(false, "Comando inválido.")) : dispatch(command, token);
    }

    public void Publish(ControlState state)
    {
        if (sockets.IsEmpty) return;
        byte[] message = StateMessage(state);
        foreach (var socket in sockets.Values) socket.Writer.TryWrite(message);
    }

    private static byte[] StateMessage(ControlState state) => JsonSerializer.SerializeToUtf8Bytes(new { type = "state", state }, Protocol.Json);

    private async Task WatchNetwork(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                bool allowed;
                try { allowed = networkAllowed(); }
                catch { allowed = false; }
                if (!allowed)
                {
                    Invalidate();
                    if (app != null) await app.StopAsync(CancellationToken.None).ConfigureAwait(false);
                    return;
                }
                _ = pairings.Snapshot();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    public void Invalidate()
    {
        if (Interlocked.Exchange(ref valid, 0) == 1) pairings.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        Invalidate();
        if (monitoring != null) await monitoring.CancelAsync();
        if (monitorTask != null) await monitorTask;
        if (app != null)
        {
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }
        monitoring?.Dispose();
    }
}
