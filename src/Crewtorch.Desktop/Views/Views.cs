using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Crewtorch.Desktop.Models;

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
public sealed partial class CrewView : UserControl { public CrewView() => InitializeComponent(); }
public sealed partial class NoCrewView : UserControl { public NoCrewView() => InitializeComponent(); }
public sealed partial class InviteView : UserControl { public InviteView() => InitializeComponent(); }
public sealed partial class RenameCrewView : UserControl { public RenameCrewView() => InitializeComponent(); }
public sealed partial class SettingsView : UserControl { public SettingsView() => InitializeComponent(); }

/// <summary>Opens a menu with the things that are rarely needed.</summary>
public sealed class MoreButton : Button
{
    public static readonly StyledProperty<IReadOnlyList<ActModel>?> ActsProperty = AvaloniaProperty.Register<MoreButton, IReadOnlyList<ActModel>?>(nameof(Acts));

    public MoreButton()
    {
        Content = "···";
        Classes.Add("more");
    }

    public IReadOnlyList<ActModel>? Acts { get => GetValue(ActsProperty); set => SetValue(ActsProperty, value); }
    protected override Type StyleKeyOverride => typeof(Button);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ActsProperty) return;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var act in Acts ?? [])
        {
            var text = new StackPanel { Children = { new TextBlock { Text = act.Label } } };
            if (act.Why is { } why) text.Children.Add(new TextBlock { Text = why, Classes = { "small" } });
            var item = new MenuItem { Header = text, Command = act.Command };
            if (act.IsDanger) item.Classes.Add("danger");
            AutomationProperties.SetName(item, act.Why is null ? act.Label : $"{act.Label}. {act.Why}");
            menu.Items.Add(item);
        }
        Flyout = menu;
    }
}

/// <summary>The picture of a player in a circle, or the first letter of the name on a color. Whoever hosts has a ring.</summary>
public sealed partial class FaceIcon : UserControl
{
    public static readonly StyledProperty<string?> InitialProperty = AvaloniaProperty.Register<FaceIcon, string?>(nameof(Initial));
    public static readonly StyledProperty<IBrush?> ColorProperty = AvaloniaProperty.Register<FaceIcon, IBrush?>(nameof(Color));
    public static readonly StyledProperty<string?> PictureProperty = AvaloniaProperty.Register<FaceIcon, string?>(nameof(Picture));
    public static readonly StyledProperty<bool> IsHostProperty = AvaloniaProperty.Register<FaceIcon, bool>(nameof(IsHost));

    public FaceIcon() => InitializeComponent();

    public string? Initial { get => GetValue(InitialProperty); set => SetValue(InitialProperty, value); }
    public IBrush? Color { get => GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    public string? Picture { get => GetValue(PictureProperty); set => SetValue(PictureProperty, value); }
    public bool IsHost { get => GetValue(IsHostProperty); set => SetValue(IsHostProperty, value); }
    internal bool HasPicture => Photo.IsVisible;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WidthProperty) (Ring.CornerRadius, LetterText.FontSize) = (new(Width / 2), Math.Round(Width * 0.41));
        if (change.Property == InitialProperty) LetterText.Text = Initial;
        if (change.Property == IsHostProperty) Ring.Classes.Set("holds", IsHost);
        if (change.Property == PictureProperty)
        {
            try { Photo.Fill = Picture is { } file ? new ImageBrush(new Bitmap(file)) { Stretch = Stretch.UniformToFill } : null; }
            // The picture is only decoration, and it may be damaged.
            catch (Exception) { Photo.Fill = null; }
            (Photo.IsVisible, LetterText.IsVisible) = (Photo.Fill is not null, Photo.Fill is null);
        }
        // Behind a picture the color would shine through at the edge.
        if (change.Property == PictureProperty || change.Property == ColorProperty) Ring.Background = HasPicture ? null : Color;
    }
}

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
