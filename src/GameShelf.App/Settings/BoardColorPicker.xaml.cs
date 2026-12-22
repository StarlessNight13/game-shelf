using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameShelf.App.Controls;
using GameShelf.App.Presentation;

namespace GameShelf.App.Settings;

internal partial class BoardColorPicker : Window
{
    private bool _updatingChannels;

    public string SelectedHexColor => Hex.Text.Trim();

    public BoardColorPicker(string title, Color color)
    {
        InitializeComponent();
        WindowTitleBarChrome.Attach(this);
        Title = $"Choose {title.ToLowerInvariant()}";
        ShowColor(color, updateHex: true);
        foreach (var channel in new[] { Red, Green, Blue, Alpha })
            channel.ValueChanged += Channel_Changed;
        Hex.TextChanged += Hex_Changed;
    }

    private void Hex_Changed(object sender, TextChangedEventArgs e)
    {
        if (_updatingChannels) return;
        var color = ShelfBoardAppearance.ParseColor(SelectedHexColor);
        UseColor.IsEnabled = color.HasValue;
        if (color is { } valid) ShowColor(valid, updateHex: false);
    }

    private void Channel_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingChannels) return;
        var color = Color.FromArgb((byte)Alpha.Value, (byte)Red.Value, (byte)Green.Value, (byte)Blue.Value);
        ShowColor(color, updateHex: true);
    }

    private void ShowColor(Color color, bool updateHex)
    {
        _updatingChannels = true;
        try
        {
            Red.Value = color.R;
            Green.Value = color.G;
            Blue.Value = color.B;
            Alpha.Value = color.A;
            ColorSample.Background = new SolidColorBrush(color);
            if (updateHex)
            {
                Hex.Text = color.A == 255 ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : color.ToString();
                UseColor.IsEnabled = true;
            }
        }
        finally { _updatingChannels = false; }
    }

    private void UseColor_Click(object sender, RoutedEventArgs e)
    {
        if (ShelfBoardAppearance.ParseColor(SelectedHexColor).HasValue) DialogResult = true;
    }
}
