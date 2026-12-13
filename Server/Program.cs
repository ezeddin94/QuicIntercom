using System.Net;
using System.Net.Quic;
using System.Text;
using QuicIntercom.Server;
using QuicIntercom.Shared;

Console.OutputEncoding = Encoding.UTF8;
Console.Title = "QUIC Intercom · Leitstelle";

// Usage: Server [--bind 0.0.0.0] [--port 4433]
var port = Cli.IntOption(args, "--port") ?? Protocol.DefaultPort;
var bind = Cli.Option(args, "--bind") is { } address ? IPAddress.Parse(address) : IPAddress.Loopback;

if (!QuicListener.IsSupported)
{
    Log.Error("QUIC wird auf diesem System nicht unterstützt (Windows 11 oder Windows Server 2022+ nötig).");
    return 1;
}

using var cts = new CancellationTokenSource();
await using var server = new QuicServer(new IPEndPoint(bind, port));

try
{
    await server.StartAsync(cts.Token);
}
catch (QuicException ex)
{
    Log.Error($"Server konnte nicht starten: {ex.Message} (Port {port} schon belegt?)");
    return 1;
}

Log.Ok($"Leitstelle läuft auf {server.LocalEndPoint}");
Log.Info($"Zertifikat-Fingerprint (SHA-256):");
Log.Info($"  {server.Fingerprint}");
Log.Info("Clients können ihn mit --fingerprint prüfen.");

new IntercomConsole
{
    Role = "QUIC Intercom · Leitstelle",
    OnTalkStart = server.StartTalking,
    OnTalkStop = server.StopTalking,
    OnMessage = server.SendChatAsync
}.Run();

Log.Info("Beende …");
cts.Cancel();
return 0;
