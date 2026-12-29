using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Markup.Xaml;
using Crewtorch.Core;

namespace Crewtorch.Desktop;

[JsonSerializable(typeof(Dictionary<string, string>))]
sealed partial class TextsJson : JsonSerializerContext;

/// <summary>All texts in one language. The sentences of the client and the server are translated by their English text.</summary>
public sealed class Texts
{
    readonly Dictionary<string, string> texts, sentences;

    Texts(string language)
    {
        Language = language;
        // Windows can use another country than the language says, and then its way to write dates is the familiar one.
        Culture = CultureInfo.CurrentCulture.TwoLetterISOLanguageName == language ? CultureInfo.CurrentCulture : CultureInfo.GetCultureInfo(language == "de" ? "de-DE" : "en-GB");
        texts = Load(language + ".json");
        sentences = language == "en" ? [] : Load($"sentences.{language}.json");
    }

    public static Texts English { get; } = new("en");
    public static Texts German { get; } = new("de");

    /// <summary>What the views use. Only changed on the UI thread, and the window is built again afterwards.</summary>
    public static Texts Current { get; set; } = English;

    /// <param name="chosen">Null for the language of Windows.</param>
    public static Texts For(string? chosen) => (chosen ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) == "de" ? German : English;

    public string Language { get; }
    public CultureInfo Culture { get; }
    public IReadOnlyCollection<string> Keys => texts.Keys;

    public string this[string key] => texts[key];
    public string this[string key, params object[] values] => string.Format(Culture, texts[key], values);

    public bool Knows(string sentence) => Language == "en" || sentences.ContainsKey(sentence);

    /// <summary>A sentence of a newer server may be unknown. Its English text is better than nothing.</summary>
    public string Say(Sentence sentence) => new Sentence(sentence.Text, [.. sentence.Values.Select(v => v is Sentence inner ? Say(inner) : v)])
        .In(sentences.GetValueOrDefault(sentence.Text, sentence.Text), Culture);

    public string When(DateTimeOffset at, DateTimeOffset now)
    {
        var (day, today) = (at.ToLocalTime(), now.ToLocalTime().Date);
        var time = day.ToString("t", Culture);
        return day.Date == today ? this["today", time] : day.Date == today.AddDays(-1) ? this["yesterday", time] : $"{day.ToString("d", Culture)} {time}";
    }

    public string Ago(DateTimeOffset at, DateTimeOffset now) => (int)(now - at).TotalMinutes switch
    {
        < 1 => this["now"],
        1 => this["minuteAgo"],
        < 60 and var minutes => this["minutesAgo", minutes],
        _ => When(at, now),
    };

    public string Played(TimeSpan time) => time.TotalHours >= 1 ? this["playedTime", (int)time.TotalHours, time.Minutes] : this["playedMinutes", time.Minutes];

    public string Size(long bytes) => bytes < 1L << 30 ? this["megabytes", bytes / 1048576.0] : this["gigabytes", bytes / 1073741824.0];

    static Dictionary<string, string> Load(string file)
    {
        using var json = typeof(Texts).Assembly.GetManifestResourceStream(file)!;
        return JsonSerializer.Deserialize(json, TextsJson.Default.DictionaryStringString)!;
    }
}

/// <summary>A text for a view: <c>{c:T host}</c>.</summary>
public sealed class T(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider services) => Texts.Current[key];
}
