using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Crewtorch.Desktop.Models;

public enum Look { Normal, Main, Danger }

/// <summary>A button: its text and what it does.</summary>
public sealed class ActModel(string label, Func<Task> run, Look look = Look.Normal, bool isEnabled = true) : ObservableObject
{
    public ActModel(string label, Action run, Look look = Look.Normal, bool isEnabled = true) : this(label, () => { run(); return Task.CompletedTask; }, look, isEnabled) { }

    public string Label { get => label; set => SetProperty(ref label, value); }
    public bool IsMain => look == Look.Main;
    public bool IsDanger => look == Look.Danger;
    public bool IsEnabled => isEnabled;

    /// <summary>Said in a menu when the action is not possible.</summary>
    public string? Why { get; init; }
    public IAsyncRelayCommand Command { get; } = new AsyncRelayCommand(run, () => isEnabled);
}

/// <summary>A question over the window. Closing it without an answer changes nothing.</summary>
public sealed class QuestionModel(string title, IReadOnlyList<string> texts, IReadOnlyList<ActModel> acts, IReadOnlyList<VersionCard>? versions = null)
{
    public string Title { get; } = title;
    public IReadOnlyList<string> Texts => texts;
    public IReadOnlyList<ActModel> Acts => acts;
    public IReadOnlyList<VersionCard>? Versions => versions;

    /// <summary>Something to fill in. It shows its own errors, because the notice of the window lies behind the question.</summary>
    public PageModel? Form { get; init; }

    /// <summary>The same question is only shown once.</summary>
    public string Key { get; init; } = title;
}

/// <summary>One of two versions to choose from.</summary>
public sealed record VersionCard(string Title, string When, string? Played, string Size, ActModel Choose, string? Why);

/// <summary>A page of the window.</summary>
public abstract class PageModel : ObservableObject
{
    /// <summary>The state of the client has changed, or some time has passed.</summary>
    public virtual void Refresh() { }

    protected void ShowAll() => OnPropertyChanged(string.Empty);
}
