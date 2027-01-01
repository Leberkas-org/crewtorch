using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Crewtorch.Desktop.Models;

namespace Crewtorch.Desktop.Views;

public sealed partial class MainWindow : Window
{
    readonly AppModel model = null!;
    IInputElement? before;
    QuestionModel? asked;

    public MainWindow() => InitializeComponent();

    public MainWindow(AppModel model) : this()
    {
        this.model = model;
        DataContext = model;
        model.PropertyChanged += OnModel;
        model.ThemeChanged += Paint;
        Paint();
        model.Copy = async text => { if (Clipboard is { } clipboard) await clipboard.SetTextAsync(text); };
        KeyDown += (_, e) =>
        {
            // Closing a question this way is the same as deciding later.
            if (e.Key != Key.Escape || !model.HasQuestion) return;
            model.CloseQuestion();
            e.Handled = true;
        };
    }

    /// <summary>For the whole app, so that notifications and menus match.</summary>
    void Paint() => Application.Current!.RequestedThemeVariant = model.Settings.Theme switch { "light" => ThemeVariant.Light, "dark" => ThemeVariant.Dark, _ => ThemeVariant.Default };

    /// <summary>The app really ends. Until then closing only hides the window.</summary>
    public bool IsEnding { get; set; }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (IsEnding || e.CloseReason == WindowCloseReason.OSShutdown) return;
        e.Cancel = true;
        Hide();
    }

    protected override void OnClosed(EventArgs e)
    {
        model.PropertyChanged -= OnModel;
        model.ThemeChanged -= Paint;
        base.OnClosed(e);
    }

    /// <summary>While a question is open, the keyboard stays in it. Afterwards it goes back to where it was.</summary>
    void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        if (model.Question == asked) return;
        if (asked is null) before = FocusManager?.GetFocusedElement();
        asked = model.Question;
        Everything.IsEnabled = asked is null;
        AutomationProperties.SetName(Shade, asked?.Title);
        Dispatcher.UIThread.Post(() =>
        {
            if (asked is null) (before as Control)?.Focus();
            else if (asked.Form is not null && Shade.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.IsEffectivelyVisible) is { } first)
            {
                first.Focus(NavigationMethod.Tab);
                first.SelectAll();
            }
            // Enter must never do something that cannot be undone.
            else QuestionActs.GetVisualDescendants().OfType<Button>().LastOrDefault(b => b.IsEffectivelyEnabled && b.DataContext is not ActModel { IsDanger: true })?.Focus(NavigationMethod.Tab);
        }, DispatcherPriority.Background);
    }
}
