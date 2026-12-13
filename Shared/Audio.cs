using System.Net.Quic;
using System.Threading.Channels;
using NAudio.Wave;

namespace QuicIntercom.Shared;

/// <summary>The local microphone. Publishes recorded audio chunks while switched on.</summary>
public sealed class Microphone : IDisposable
{
    private readonly WaveInEvent _waveIn = new() { WaveFormat = Protocol.AudioFormat, BufferMilliseconds = 40 };

    public event Action<ReadOnlyMemory<byte>>? Captured;
    public bool IsOn { get; private set; }

    public Microphone()
    {
        _waveIn.DataAvailable += (_, e) =>
        {
            // NAudio reuses its buffer, so we hand out a copy
            var chunk = e.Buffer.AsSpan(0, e.BytesRecorded).ToArray();
            Captured?.Invoke(chunk);
        };
    }

    public void Start()
    {
        if (IsOn) return;
        _waveIn.StartRecording();
        IsOn = true;
    }

    public void Stop()
    {
        if (!IsOn) return;
        _waveIn.StopRecording();
        IsOn = false;
    }

    public void Dispose()
    {
        Stop();
        _waveIn.Dispose();
    }
}

/// <summary>
/// Sends audio chunks to one QUIC stream. Chunks are queued and written by a single loop,
/// because a QuicStream does not allow overlapping writes. If the network is slow,
/// the oldest chunks are dropped. For live voice, late audio is worse than lost audio.
/// </summary>
public sealed class AudioSender
{
    private readonly Channel<ReadOnlyMemory<byte>> _queue =
        Channel.CreateBounded<ReadOnlyMemory<byte>>(new BoundedChannelOptions(50)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });

    public void Enqueue(ReadOnlyMemory<byte> chunk) => _queue.Writer.TryWrite(chunk);

    public void Complete() => _queue.Writer.TryComplete();

    public async Task RunAsync(QuicStream stream, CancellationToken ct)
    {
        try
        {
            await foreach (var chunk in _queue.Reader.ReadAllAsync(ct))
                await stream.WriteAsync(chunk, ct);
        }
        catch (Exception ex) when (ex is QuicException or OperationCanceledException or ObjectDisposedException or System.Net.Sockets.SocketException)
        {
            // connection closed
        }
    }
}

/// <summary>Plays audio arriving on a QUIC stream through the default speaker.</summary>
public static class AudioPlayer
{
    private static readonly TimeSpan SpeechGap = TimeSpan.FromMilliseconds(600);

    public static async Task PlayAsync(QuicStream stream, string speaker, CancellationToken ct)
    {
        var provider = new BufferedWaveProvider(Protocol.AudioFormat)
        {
            BufferDuration = TimeSpan.FromSeconds(2),
            DiscardOnBufferOverflow = true
        };
        using var output = new WaveOutEvent { DesiredLatency = 150 };
        output.Init(provider);
        output.Play();

        var buffer = new byte[4096];
        var lastAudio = DateTime.MinValue;
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                // Show who is talking when audio starts again after a pause
                if (DateTime.UtcNow - lastAudio > SpeechGap)
                    Log.Audio($"{speaker} spricht …");
                lastAudio = DateTime.UtcNow;

                provider.AddSamples(buffer, 0, read);
            }
        }
        catch (Exception ex) when (ex is QuicException or OperationCanceledException or System.Net.Sockets.SocketException)
        {
            // connection closed
        }
        output.Stop();
    }
}
