using System.Runtime.InteropServices;

namespace QuicIntercom.Shared;

/// <summary>
/// Keyboard control for both apps:
///   hold SPACE → talk (push-to-talk, like a radio)
///   ENTER      → type a text message
///   ESC        → quit
///
/// A normal console only tells us when a key is pressed, not when it is released.
/// For push-to-talk we need both, so we read raw key events from the Windows console.
/// </summary>
public sealed class IntercomConsole
{
    public required string Role { get; init; }
    public required Action OnTalkStart { get; init; }
    public required Action OnTalkStop { get; init; }
    public required Func<string, Task> OnMessage { get; init; }

    private bool _talking;

    public void Run()
    {
        PrintHelp();

        var handle = GetStdHandle(STD_INPUT_HANDLE);
        var records = new INPUT_RECORD[16];

        while (true)
        {
            if (!ReadConsoleInputW(handle, records, records.Length, out var count))
            {
                // No real console (e.g. input redirected): fall back to simple line commands
                RunLineMode();
                return;
            }

            for (var i = 0; i < count; i++)
            {
                if (records[i].EventType != KEY_EVENT) continue;

                var key = (ConsoleKey)records[i].KeyEvent.wVirtualKeyCode;
                var isDown = records[i].KeyEvent.bKeyDown != 0;

                switch (key)
                {
                    case ConsoleKey.Spacebar when isDown && !_talking:
                        StartTalking();
                        break;

                    case ConsoleKey.Spacebar when !isDown && _talking:
                        StopTalking();
                        break;

                    case ConsoleKey.Enter when isDown:
                        if (_talking) StopTalking();
                        PromptMessage();
                        break;

                    case ConsoleKey.Escape when isDown:
                        if (_talking) StopTalking();
                        return;
                }
            }
        }
    }

    private void StartTalking()
    {
        _talking = true;
        OnTalkStart();
        Log.Talk("Sende … (Leertaste loslassen zum Beenden)");
    }

    private void StopTalking()
    {
        _talking = false;
        OnTalkStop();
        Log.Talk("Senden beendet");
    }

    private void PromptMessage()
    {
        Console.Write("Nachricht > ");
        var text = Console.ReadLine();
        if (!string.IsNullOrWhiteSpace(text))
            Send(text.Trim());
    }

    private void Send(string text)
    {
        try
        {
            OnMessage(text).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Log.Error($"Nachricht konnte nicht gesendet werden: {ex.Message}");
        }
    }

    private void RunLineMode()
    {
        Log.Warn("Keine Tastatur-Events verfügbar. Befehle: 't' = Sprechen an/aus, 'exit' = beenden, alles andere = Nachricht");
        while (Console.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.Length == 0) continue;
            if (line.Equals("exit", StringComparison.OrdinalIgnoreCase)) break;
            if (line.Equals("t", StringComparison.OrdinalIgnoreCase))
            {
                if (_talking) StopTalking(); else StartTalking();
                continue;
            }
            Send(line);
        }
        if (_talking) StopTalking();
    }

    private void PrintHelp()
    {
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine();
        Console.WriteLine($"  {Role}");
        Console.WriteLine("  [Leertaste] halten  → sprechen (Push-to-Talk)");
        Console.WriteLine("  [Enter]             → Textnachricht schreiben");
        Console.WriteLine("  [Esc]               → beenden");
        Console.WriteLine();
        Console.ResetColor();
    }

    // ─── Windows console API ───────────────────────────────────────────────

    private const int STD_INPUT_HANDLE = -10;
    private const ushort KEY_EVENT = 0x0001;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadConsoleInputW(
        IntPtr hConsoleInput, [Out] INPUT_RECORD[] lpBuffer, int nLength, out int lpNumberOfEventsRead);

    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode)]
    private struct INPUT_RECORD
    {
        [FieldOffset(0)] public ushort EventType;
        [FieldOffset(4)] public KEY_EVENT_RECORD KeyEvent;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct KEY_EVENT_RECORD
    {
        public int bKeyDown;
        public ushort wRepeatCount;
        public ushort wVirtualKeyCode;
        public ushort wVirtualScanCode;
        public char UnicodeChar;
        public uint dwControlKeyState;
    }
}
