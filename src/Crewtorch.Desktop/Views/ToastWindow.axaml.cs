using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Crewtorch.Desktop.Models;

namespace Crewtorch.Desktop.Views;

/// <summary>A message in the corner of the screen. It never takes the keyboard away from the game.</summary>
public sealed partial class ToastWindow : Window
{
    static readonly List<ToastWindow> Open = [];
    static readonly TimeSpan Visible = TimeSpan.FromSeconds(10);
    const int MostAtOnce = 4;

    public ToastWindow() => InitializeComponent();

    public static void Show(Toast toast, Action clicked)
    {
        if (Open.Count >= MostAtOnce) Open[0].Close();
        var window = new ToastWindow { DataContext = toast };
        window.PointerPressed += (_, _) => { window.Close(); clicked(); };
        window.Closed += (_, _) => { Open.Remove(window); Arrange(); };
        window.Opened += (_, _) => Arrange();
        Open.Add(window);
        window.Show();
        DispatcherTimer.RunOnce(window.Close, Visible);
    }

    public static void CloseAll()
    {
        foreach (var window in Open.ToList()) window.Close();
    }

    static void Arrange()
    {
        double bottom = 0;
        foreach (var window in Open)
        {
            if (window.Screens.Primary is not { } screen) return;
            var (width, height) = (window.Bounds.Width * screen.Scaling, window.Bounds.Height * screen.Scaling);
            bottom += height + 12 * screen.Scaling;
            window.Position = new PixelPoint((int)(screen.WorkingArea.Right - width - 16 * screen.Scaling), (int)(screen.WorkingArea.Bottom - bottom));
        }
    }
}
