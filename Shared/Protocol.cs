using System.Net.Quic;
using System.Net.Security;
using NAudio.Wave;

namespace QuicIntercom.Shared;

/// <summary>What a QUIC stream carries. Sent as the very first byte of every stream.</summary>
public enum StreamKind : byte
{
    Audio = 1,
    Chat = 2
}

/// <summary>
/// The wire protocol shared by client and server.
///
/// One QUIC connection per client, carrying two independent streams (QUIC multiplexing):
///   • Audio stream: [0x01] followed by raw PCM, 16 kHz / 16 bit / mono, in both directions
///   • Chat stream:  [0x02] followed by frames of [4-byte length, big-endian][UTF-8 text]
/// </summary>
public static class Protocol
{
    public const int DefaultPort = 4433;
    public const long StreamErrorCode = 0x0A;
    public const long CloseErrorCode = 0x0B;
    public const int MaxChatBytes = 64 * 1024;

    /// <summary>ALPN name both sides must agree on during the TLS handshake.</summary>
    public static readonly SslApplicationProtocol Alpn = new("quic-intercom");

    /// <summary>Telephone-quality audio: 16 kHz, 16 bit, mono (32 KB/s).</summary>
    public static readonly WaveFormat AudioFormat = new(16000, 16, 1);

    public static async Task<StreamKind> ReadKindAsync(QuicStream stream, CancellationToken ct)
    {
        var buffer = new byte[1];
        await stream.ReadExactlyAsync(buffer, ct);
        return (StreamKind)buffer[0];
    }

    /// <summary>
    /// Writes the stream header. Also makes the stream visible to the peer:
    /// QUIC only announces a new stream once the first byte is sent.
    /// </summary>
    public static ValueTask WriteKindAsync(QuicStream stream, StreamKind kind, CancellationToken ct) =>
        stream.WriteAsync(new[] { (byte)kind }, ct);

    /// <summary>Reads exactly buffer.Length bytes. Returns false if the stream or connection ended.</summary>
    public static async Task<bool> TryReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        try
        {
            await stream.ReadExactlyAsync(buffer, ct);
            return true;
        }
        catch (Exception ex) when (ex is EndOfStreamException or QuicException or OperationCanceledException or System.Net.Sockets.SocketException)
        {
            return false;
        }
    }
}
