using System.Buffers.Binary;
using System.Net.Quic;
using System.Runtime.CompilerServices;
using System.Text;

namespace QuicIntercom.Shared;

/// <summary>
/// Text messages over a QUIC stream. Each message is framed as
/// [4-byte length, big-endian][UTF-8 bytes] so the receiver knows where it ends.
/// </summary>
public sealed class ChatChannel
{
    private readonly QuicStream _stream;
    private readonly SemaphoreSlim _writeLock = new(1, 1); // a QuicStream allows only one writer at a time

    public ChatChannel(QuicStream stream) => _stream = stream;

    public async Task SendAsync(string text, CancellationToken ct = default)
    {
        var payload = Encoding.UTF8.GetBytes(text);
        if (payload.Length > Protocol.MaxChatBytes)
            throw new ArgumentException($"Nachricht ist zu lang (max. {Protocol.MaxChatBytes} Bytes).", nameof(text));

        var frame = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, payload.Length);
        payload.CopyTo(frame, 4);

        await _writeLock.WaitAsync(ct);
        try
        {
            await _stream.WriteAsync(frame, ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Yields incoming messages until the peer closes the stream.</summary>
    public async IAsyncEnumerable<string> ReadAllAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        var header = new byte[4];
        while (await Protocol.TryReadExactlyAsync(_stream, header, ct))
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(header);
            if (length is < 0 or > Protocol.MaxChatBytes)
                throw new InvalidDataException($"Ungültige Nachrichtenlänge: {length}");

            var payload = new byte[length];
            if (!await Protocol.TryReadExactlyAsync(_stream, payload, ct))
                yield break;

            yield return Encoding.UTF8.GetString(payload);
        }
    }
}
