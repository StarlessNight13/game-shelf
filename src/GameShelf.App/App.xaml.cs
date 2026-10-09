using System.IO;
using System.Windows;

namespace GameShelf.App;

public partial class App : Application
{
    public string? SampleArtworkDirectory { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Length == 2 && e.Args[0] == "--sample-artwork")
        {
            try
            {
                SampleArtworkDirectory = Path.GetFullPath(e.Args[1]);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                MessageBox.Show("The sample artwork folder is not a valid local path.", "Preview artwork");
                Shutdown(1);
                return;
            }
        }
        else if (e.Args.Length != 0)
        {
            MessageBox.Show("Usage: GameShelf.App [--sample-artwork <local folder>]", "Preview artwork");
            Shutdown(1);
            return;
        }

        base.OnStartup(e);
    }
}
