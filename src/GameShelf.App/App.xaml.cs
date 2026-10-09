using System.IO;
using System.Windows;

namespace GameShelf.App;

public partial class App : Application
{
    public string? SampleArtworkDirectory { get; private set; }
    public bool StartOnDesktop { get; private set; }
    public int MonitorIndex { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            for (var i = 0; i < e.Args.Length; i++)
            {
                switch (e.Args[i])
                {
                    case "--desktop": StartOnDesktop = true; break;
                    case "--sample-artwork" when i + 1 < e.Args.Length:
                        SampleArtworkDirectory = Path.GetFullPath(e.Args[++i]); break;
                    case "--monitor" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var index) && index >= 0:
                        MonitorIndex = index; i++; break;
                    default: throw new ArgumentException("Unknown or incomplete option.");
                }
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            MessageBox.Show("Usage: GameShelf.App [--desktop] [--monitor <zero-based index>] [--sample-artwork <local folder>]", "Game Shelf");
            Shutdown(1);
            return;
        }

        base.OnStartup(e);
    }
}
