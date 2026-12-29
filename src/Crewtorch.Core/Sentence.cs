using System.Globalization;

namespace Crewtorch.Core;

/// <summary>
/// Something to tell the player. The English text with places for values also serves as the key of its translations.
/// </summary>
public sealed class Sentence(string text, params object[] values) : IEquatable<Sentence>
{
    public string Text => text;
    public IReadOnlyList<object> Values => values;

    public string In(string translated, CultureInfo culture) => values.Length == 0 ? translated : string.Format(culture, translated, values);

    public override string ToString() => In(text, CultureInfo.CurrentCulture);
    public bool Equals(Sentence? other) => other is not null && text == other.Text && values.SequenceEqual(other.Values);
    public override bool Equals(object? obj) => Equals(obj as Sentence);
    public override int GetHashCode() => text.GetHashCode(StringComparison.Ordinal);
}
