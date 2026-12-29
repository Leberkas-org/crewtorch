using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace Crewtorch.Desktop.Views;

public sealed partial class Torch : UserControl { public Torch() => InitializeComponent(); }
public sealed partial class Logo : UserControl { public Logo() => InitializeComponent(); }
public sealed partial class CrewLine : UserControl { public CrewLine() => InitializeComponent(); }
public sealed partial class SignInView : UserControl { public SignInView() => InitializeComponent(); }
public sealed partial class JoinView : UserControl { public JoinView() => InitializeComponent(); }
public sealed partial class OverviewView : UserControl { public OverviewView() => InitializeComponent(); }
public sealed partial class WorldView : UserControl { public WorldView() => InitializeComponent(); }
public sealed partial class ShareView : UserControl { public ShareView() => InitializeComponent(); }
public sealed partial class CrewsView : UserControl { public CrewsView() => InitializeComponent(); }
public sealed partial class SettingsView : UserControl { public SettingsView() => InitializeComponent(); }

/// <summary>The icon of a game from Steam's own files, or the first letter of its name.</summary>
public sealed partial class GameIcon : UserControl
{
    public static readonly StyledProperty<string?> LetterProperty = AvaloniaProperty.Register<GameIcon, string?>(nameof(Letter));
    public static readonly StyledProperty<string?> FileProperty = AvaloniaProperty.Register<GameIcon, string?>(nameof(File));

    public GameIcon() => InitializeComponent();

    public string? Letter { get => GetValue(LetterProperty); set => SetValue(LetterProperty, value); }
    public string? File { get => GetValue(FileProperty); set => SetValue(FileProperty, value); }
    internal bool HasPicture => Picture.Source is not null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LetterProperty) LetterText.Text = Letter;
        if (change.Property != FileProperty) return;
        try
        {
            Picture.Source = File is { } file ? new Bitmap(file) : null;
        }
        catch (Exception)
        {
            // The picture is only decoration. Steam may be replacing it, or it is damaged.
            Picture.Source = null;
        }
    }
}
