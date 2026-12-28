namespace ChordGenius;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var single = new Mutex(true, "ChordGenius.SingleInstance", out var first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.Dark);
        Application.Run(new MainForm(openPractice: args.Contains("--practice")));
    }
}
