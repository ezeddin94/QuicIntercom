using System.Net;
using System.Net.Quic;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using QuicIntercom.Client;
using QuicIntercom.Shared;

Console.OutputEncoding = Encoding.UTF8;
Console.Title = "QUIC Intercom · Einsatzkraft";

// Usage: Client [host] [--port 4433] [--fingerprint AA:BB:…]
var host = Cli.Positional(args, 0) ?? "127.0.0.1";
var port = Cli.IntOption(args, "--port") ?? Protocol.DefaultPort;
var fingerprint = Cli.Option(args, "--fingerprint");

if (!QuicConnection.IsSupported)
{
    Log.Error("QUIC wird auf diesem System nicht unterstützt (Windows 11 oder Windows Server 2022+ nötig).");
    return 1;
}

IPAddress address;
try
{
    address = IPAddress.TryParse(host, out var parsed)
        ? parsed
        : (await Dns.GetHostAddressesAsync(host)).First(a => a.AddressFamily == AddressFamily.InterNetwork);
}
catch (Exception ex) when (ex is SocketException or InvalidOperationException)
{
    Log.Error($"Host '{host}' nicht gefunden.");
    return 1;
}

await using var client = new QuicClient();
Log.Info($"Verbinde mit {address}:{port} …");

try
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    await client.ConnectAsync(new IPEndPoint(address, port), fingerprint, timeout.Token);
}
catch (Exception ex) when (ex is QuicException or AuthenticationException or OperationCanceledException or SocketException)
{
    Log.Error($"Verbindung fehlgeschlagen: {ex.Message}");
    Log.Info(ex is SocketException
        ? $"Unter {address}:{port} läuft kein Server. Starte zuerst den Server (dotnet run --project Server)."
        : "Läuft der Server? Stimmen Adresse, Port und Fingerprint?");
    return 1;
}

Log.Ok($"Verbunden mit Leitstelle {client.RemoteEndPoint}");
_ = client.Completion.ContinueWith(
    _ => Log.Warn("Verbindung zur Leitstelle getrennt. [Esc] zum Beenden."),
    TaskScheduler.Default);

new IntercomConsole
{
    Role = "QUIC Intercom · Einsatzkraft",
    OnTalkStart = client.StartTalking,
    OnTalkStop = client.StopTalking,
    OnMessage = client.SendChatAsync
}.Run();

Log.Info("Beende …");
return 0;
