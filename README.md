# 📻 QUIC Intercom

**Push-to-talk voice and group chat over QUIC**, written in **C# / .NET 10** with `System.Net.Quic` and NAudio.

Think of a radio dispatch system: a **dispatcher** (server, "Leitstelle") and any number of **field units** (clients, "Einsatzkräfte"). Hold the space bar to talk, press Enter to send a text message. Everything runs over one encrypted QUIC connection per client.

![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-512BD4?logo=dotnet&logoColor=white)
![QUIC](https://img.shields.io/badge/QUIC-HTTP%2F3%20transport-0A66C2)
![TLS 1.3](https://img.shields.io/badge/TLS-1.3-2E7D32)
![Windows](https://img.shields.io/badge/Windows-11-0078D6?logo=windows&logoColor=white)

## ✨ Features

- 🎙️ **Push-to-talk:** hold `Space` to talk, like a radio
- 🔊 **Live audio** in both directions (16 kHz / 16 bit / mono PCM)
- 💬 **Group chat:** messages from one client are forwarded to all others
- 👥 **Multiple clients** at the same time, with join/leave notifications and "… is talking" indicator
- 🔐 **TLS 1.3 built in** (QUIC is always encrypted), with a fresh self-signed certificate on every server start
- 📌 **Certificate pinning:** clients can verify the server via its SHA-256 fingerprint
- 🧵 **Clean async design:** bounded send queues, no overlapping writes, graceful disconnects

## 🤔 Why QUIC?

| | TCP | **QUIC** |
|---|---|---|
| Transport | TCP | UDP |
| Encryption | optional (TLS on top) | **always** (TLS 1.3 built in) |
| Several data streams | one connection per stream, or head-of-line blocking | **many independent streams in one connection** |
| Lost packet | blocks everything behind it | only blocks its own stream |
| Connection setup | TCP + TLS handshakes | 1 round trip |

This project uses exactly that: **audio and chat are two separate streams on the same connection**. A lost audio packet never delays a chat message, and the other way round.

## 🚀 Getting started

**Requirements:** Windows 11 or Windows Server 2022+ (MsQuic is part of Windows), [.NET 10 SDK](https://dotnet.microsoft.com/download), microphone and speakers/headset.

```powershell
git clone https://github.com/ezeddin94/QuicIntercom.git
cd QuicIntercom

# Terminal 1: dispatcher
dotnet run --project Server

# Terminal 2 (and 3, 4, …): field units
dotnet run --project Client
```

Over the network:

```powershell
# Server: listen on all interfaces (allow UDP 4433 in the firewall)
dotnet run --project Server -- --bind 0.0.0.0

# Client: connect and verify the certificate with the fingerprint the server prints
dotnet run --project Client -- 192.168.1.50 --fingerprint 3F:A2:…:9C
```

| Key | Action |
|---|---|
| hold `Space` | talk (push-to-talk) |
| `Enter` | write a text message |
| `Esc` | quit |

## 🧩 How it works

```
 Client (Einsatzkraft)                                     Server (Leitstelle)
┌──────────────────────┐       one QUIC connection        ┌──────────────────────┐
│ Microphone ─► Sender │══ stream 1 [0x01] audio ════════►│ Player (per client)  │
│ Player ◄─────────────│◄═════════════════════════════════│ Sender ◄─ Microphone │
│                      │                                  │                      │
│ Chat ◄─────────────► │◄═ stream 2 [0x02] chat ═════════►│ Chat ─► other clients│
└──────────────────────┘      [len:4][UTF-8] frames       └──────────────────────┘
```

**Protocol**
- Every stream starts with **one byte** for its type: `0x01` audio, `0x02` chat. (QUIC only announces a stream to the other side once its first byte is sent.)
- **Audio:** raw PCM 16 kHz / 16 bit / mono, sent in 40 ms chunks.
- **Chat:** frames of `[4-byte length, big-endian][UTF-8 text]`, max 64 KB.
- **ALPN:** `quic-intercom`

**Project structure**

| Project | Content |
|---|---|
| `Shared/Protocol.cs` | Stream types, constants, helpers for reading |
| `Shared/ChatChannel.cs` | Length-prefixed text messages over a stream |
| `Shared/Audio.cs` | `Microphone`, `AudioSender` (bounded queue), `AudioPlayer` |
| `Shared/DevCertificate.cs` | Self-signed certificate + SHA-256 fingerprint |
| `Shared/IntercomConsole.cs` | Push-to-talk keyboard handling (raw Windows console key events) |
| `Server/QuicServer.cs` | Listener, client management, audio broadcast, chat relay |
| `Client/QuicClient.cs` | Connection, the two streams, certificate pinning |

## 🔐 Security notes

- The certificate is self-signed and created at startup. Without `--fingerprint` the client accepts it after a warning (**demo mode**). With `--fingerprint` it only accepts that exact certificate.
- For production use a certificate from a real CA and remove the demo mode.

## 🛣️ Ideas for next steps

- [ ] Audio compression with Opus (≈ 10× less bandwidth)
- [ ] Talk groups / channels (like TETRA groups)
- [ ] Forward audio between clients, not only to the dispatcher
- [ ] Jitter buffer and packet loss statistics
- [ ] GUI (WPF / Avalonia)
