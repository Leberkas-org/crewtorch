using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
