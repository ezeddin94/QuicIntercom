namespace QuicIntercom.Shared;

/// <summary>Thread-safe colored console output with timestamps.</summary>
public static class Log
{
    private static readonly Lock Gate = new();

    public static void Info(string text)  => Write("•", text, ConsoleColor.Gray);
    public static void Ok(string text)    => Write("✔", text, ConsoleColor.Green);
    public static void Warn(string text)  => Write("⚠", text, ConsoleColor.Yellow);
    public static void Error(string text) => Write("✖", text, ConsoleColor.Red);
    public static void Chat(string text)  => Write("💬", text, ConsoleColor.Cyan);
    public static void Audio(string text) => Write("🔊", text, ConsoleColor.Magenta);
    public static void Talk(string text)  => Write("🎙", text, ConsoleColor.DarkYellow);

    private static void Write(string icon, string text, ConsoleColor color)
    {
        lock (Gate)
        {
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write($"{DateTime.Now:HH:mm:ss} ");
            Console.ForegroundColor = color;
            Console.WriteLine($"{icon} {text}");
            Console.ResetColor();
        }
    }
}

/// <summary>Tiny command-line helper.</summary>
public static class Cli
{
    public static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public static int? IntOption(string[] args, string name) =>
        int.TryParse(Option(args, name), out var value) ? value : null;

    /// <summary>Arguments that are not --options or their values.</summary>
    public static string? Positional(string[] args, int index)
    {
        var values = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--")) { i++; continue; }
            values.Add(args[i]);
        }
        return index < values.Count ? values[index] : null;
    }
}
