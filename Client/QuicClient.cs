using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using QuicIntercom.Shared;

namespace QuicIntercom.Client;

/// <summary>
/// A field unit ("Einsatzkraft"). Opens ONE QUIC connection to the server with two streams:
/// audio (both directions) and chat. Thanks to QUIC multiplexing, a lost audio packet
/// never blocks a chat message and the other way round. With TCP it would.
/// </summary>
public sealed class QuicClient : IAsyncDisposable
{
    private readonly Microphone _microphone = new();
    private readonly AudioSender _audio = new();
    private QuicConnection? _connection;
    private ChatChannel? _chat;

    /// <summary>Completes when the connection to the server ends.</summary>
    public Task Completion { get; private set; } = Task.CompletedTask;

    public IPEndPoint? RemoteEndPoint => _connection?.RemoteEndPoint;

    public async Task ConnectAsync(IPEndPoint server, string? expectedFingerprint, CancellationToken ct)
    {
        var options = new QuicClientConnectionOptions
        {
            RemoteEndPoint = server,
            DefaultStreamErrorCode = Protocol.StreamErrorCode,
            DefaultCloseErrorCode = Protocol.CloseErrorCode,
            IdleTimeout = TimeSpan.FromMinutes(5),
            KeepAliveInterval = TimeSpan.FromSeconds(15),
            MaxInboundBidirectionalStreams = 0,
            MaxInboundUnidirectionalStreams = 0,
            ClientAuthenticationOptions = new SslClientAuthenticationOptions
            {
                ApplicationProtocols = [Protocol.Alpn],
                TargetHost = "localhost",
                RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                    ValidateServerCertificate(certificate, errors, expectedFingerprint)
            }
        };

        _connection = await QuicConnection.ConnectAsync(options, ct);

        // Stream 1: audio. Writing the header byte makes the stream visible to the server.
        var audioStream = await _connection.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, ct);
        await Protocol.WriteKindAsync(audioStream, StreamKind.Audio, ct);

        // Stream 2: chat
        var chatStream = await _connection.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, ct);
        await Protocol.WriteKindAsync(chatStream, StreamKind.Chat, ct);
        _chat = new ChatChannel(chatStream);

        _microphone.Captured += _audio.Enqueue;
        _ = _audio.RunAsync(audioStream, ct);

        var playback = AudioPlayer.PlayAsync(audioStream, "Leitstelle", ct);
        var chat = ReceiveChatAsync(ct);
        Completion = Task.WhenAny(playback, chat);
    }

    public void StartTalking() => _microphone.Start();
    public void StopTalking() => _microphone.Stop();

    public async Task SendChatAsync(string text)
    {
        if (_chat is null) throw new InvalidOperationException("Nicht verbunden.");
        await _chat.SendAsync(text);
        Log.Chat($"Du: {text}");
    }

    private async Task ReceiveChatAsync(CancellationToken ct)
    {
        await foreach (var text in _chat!.ReadAllAsync(ct))
            Log.Chat(text);
    }

    /// <summary>
    /// The server uses a self-signed certificate, so normal validation fails.
    /// With --fingerprint the client accepts only that exact certificate (certificate pinning).
    /// Without it, any certificate is accepted (demo mode) and a warning is shown.
    /// </summary>
    private static bool ValidateServerCertificate(X509Certificate? certificate, SslPolicyErrors errors, string? expectedFingerprint)
    {
        if (errors == SslPolicyErrors.None) return true;
        if (certificate is null) return false;

        if (expectedFingerprint is null)
        {
            Log.Warn("Server-Zertifikat wird ungeprüft akzeptiert (Demo-Modus). Sicherer: --fingerprint <Wert vom Server>");
            return true;
        }

        if (DevCertificate.FingerprintMatches(certificate, expectedFingerprint))
        {
            Log.Ok("Server-Zertifikat geprüft: Fingerprint stimmt");
            return true;
        }

        Log.Error($"Fingerprint stimmt NICHT. Erwartet {expectedFingerprint}, erhalten {DevCertificate.Fingerprint(certificate)}");
        return false;
    }

    public async ValueTask DisposeAsync()
    {
        _microphone.Dispose();
        _audio.Complete();
        if (_connection is not null)
        {
            try { await _connection.CloseAsync(0); } catch (QuicException) { }
            await _connection.DisposeAsync();
        }
    }
}
