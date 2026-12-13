using System.Collections.Concurrent;
using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using QuicIntercom.Shared;

namespace QuicIntercom.Server;

/// <summary>
/// The dispatcher ("Leitstelle"). Accepts any number of clients.
///   • Audio from each client is played on the server's speaker.
///   • The server's microphone goes to all clients (push-to-talk).
///   • Chat messages are shown and forwarded to all other clients (group chat).
/// </summary>
public sealed class QuicServer : IAsyncDisposable
{
    private readonly IPEndPoint _endpoint;
    private readonly X509Certificate2 _certificate = DevCertificate.CreateSelfSigned();
    private readonly Microphone _microphone = new();
    private readonly ConcurrentDictionary<int, Peer> _peers = new();
    private QuicListener? _listener;
    private int _nextPeerId;

    public QuicServer(IPEndPoint endpoint) => _endpoint = endpoint;

    public string Fingerprint => DevCertificate.Fingerprint(_certificate);
    public IPEndPoint LocalEndPoint => _listener?.LocalEndPoint ?? _endpoint;
    public int ClientCount => _peers.Count;

    public async Task StartAsync(CancellationToken ct)
    {
        var connectionOptions = new QuicServerConnectionOptions
        {
            DefaultStreamErrorCode = Protocol.StreamErrorCode,
            DefaultCloseErrorCode = Protocol.CloseErrorCode,
            IdleTimeout = TimeSpan.FromMinutes(5),
            KeepAliveInterval = TimeSpan.FromSeconds(15),
            MaxInboundBidirectionalStreams = 4,
            MaxInboundUnidirectionalStreams = 0,
            ServerAuthenticationOptions = new SslServerAuthenticationOptions
            {
                ApplicationProtocols = [Protocol.Alpn],
                ServerCertificate = _certificate
            }
        };

        _listener = await QuicListener.ListenAsync(new QuicListenerOptions
        {
            ListenEndPoint = _endpoint,
            ApplicationProtocols = [Protocol.Alpn],
            ConnectionOptionsCallback = (_, _, _) => ValueTask.FromResult(connectionOptions)
        }, ct);

        // Server microphone → every connected client
        _microphone.Captured += chunk =>
        {
            foreach (var peer in _peers.Values)
                peer.Audio.Enqueue(chunk);
        };

        _ = AcceptLoopAsync(ct);
    }

    public void StartTalking() => _microphone.Start();
    public void StopTalking() => _microphone.Stop();

    /// <summary>Message typed at the server, sent to all clients.</summary>
    public async Task SendChatAsync(string text)
    {
        if (_peers.IsEmpty)
        {
            Log.Warn("Kein Client verbunden, Nachricht nicht gesendet.");
            return;
        }
        await BroadcastChatAsync($"Leitstelle: {text}", exceptPeerId: null, CancellationToken.None);
        Log.Chat($"Du: {text}");
    }

    // ─── Connections ───────────────────────────────────────────────────────

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            QuicConnection connection;
            try
            {
                connection = await _listener!.AcceptConnectionAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (ex is QuicException or System.Security.Authentication.AuthenticationException or System.Net.Sockets.SocketException)
            {
                Log.Warn($"Verbindungsversuch abgelehnt: {ex.Message}");
                continue;
            }

            var peer = new Peer(Interlocked.Increment(ref _nextPeerId), connection);
            _peers[peer.Id] = peer;
            Log.Ok($"{peer.Name} verbunden ({_peers.Count} online)");
            _ = HandlePeerAsync(peer, ct);
        }
    }

    private async Task HandlePeerAsync(Peer peer, CancellationToken ct)
    {
        var tasks = new List<Task>();
        try
        {
            // Each client opens exactly two streams: one for audio, one for chat
            for (var i = 0; i < 2; i++)
            {
                var stream = await peer.Connection.AcceptInboundStreamAsync(ct);
                switch (await Protocol.ReadKindAsync(stream, ct))
                {
                    case StreamKind.Audio:
                        tasks.Add(AudioPlayer.PlayAsync(stream, peer.Name, ct));
                        _ = peer.Audio.RunAsync(stream, ct);
                        break;

                    case StreamKind.Chat:
                        peer.Chat = new ChatChannel(stream);
                        tasks.Add(ReceiveChatAsync(peer, ct));
                        break;

                    default:
                        Log.Warn($"{peer.Name}: unbekannter Stream-Typ, wird ignoriert");
                        stream.Abort(QuicAbortDirection.Both, Protocol.StreamErrorCode);
                        break;
                }
            }

            // As soon as audio or chat ends, the client is gone
            await Task.WhenAny(tasks);
        }
        catch (Exception ex) when (ex is QuicException or OperationCanceledException or EndOfStreamException or InvalidDataException or System.Net.Sockets.SocketException)
        {
            // client disconnected or sent garbage
        }
        finally
        {
            _peers.TryRemove(peer.Id, out _);
            peer.Audio.Complete();
            await peer.Connection.DisposeAsync();
            Log.Info($"{peer.Name} getrennt ({_peers.Count} online)");
        }
    }

    private async Task ReceiveChatAsync(Peer peer, CancellationToken ct)
    {
        await foreach (var text in peer.Chat!.ReadAllAsync(ct))
        {
            Log.Chat($"{peer.Name}: {text}");
            await BroadcastChatAsync($"{peer.Name}: {text}", peer.Id, ct);
        }
    }

    private async Task BroadcastChatAsync(string text, int? exceptPeerId, CancellationToken ct)
    {
        foreach (var peer in _peers.Values)
        {
            if (peer.Id == exceptPeerId || peer.Chat is not { } chat) continue;
            try
            {
                await chat.SendAsync(text, ct);
            }
            catch (Exception ex) when (ex is QuicException or ObjectDisposedException or System.Net.Sockets.SocketException)
            {
                // that client just left
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _microphone.Dispose();
        foreach (var peer in _peers.Values)
        {
            peer.Audio.Complete();
            try { await peer.Connection.CloseAsync(0); } catch (QuicException) { }
            await peer.Connection.DisposeAsync();
        }
        if (_listener is not null) await _listener.DisposeAsync();
        _certificate.Dispose();
    }

    private sealed class Peer(int id, QuicConnection connection)
    {
        public int Id { get; } = id;
        public QuicConnection Connection { get; } = connection;
        public AudioSender Audio { get; } = new();
        public ChatChannel? Chat { get; set; }
        public string Name { get; } = $"Client #{id} ({connection.RemoteEndPoint})";
    }
}
