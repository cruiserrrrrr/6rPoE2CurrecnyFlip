namespace Exchange.Core.Localization;

/// <summary>Retains message identity and values so cached results follow the UI language.</summary>
public sealed class LocalizedMessage(string key, params object?[] arguments) : IEquatable<LocalizedMessage>
{
    public string Key { get; } = key;
    public IReadOnlyList<object?> Arguments { get; } = Array.AsReadOnly(arguments.ToArray());
    public string Text => L10n.Get(Key, Arguments.ToArray());
    public override string ToString() => Text;
    public bool Equals(LocalizedMessage? other) => other is not null && Key == other.Key && Arguments.SequenceEqual(other.Arguments);
    public override bool Equals(object? other) => other is LocalizedMessage message && Equals(message);
    public override int GetHashCode()
    {
        var hash = new HashCode(); hash.Add(Key);
        foreach (var argument in Arguments) hash.Add(argument);
        return hash.ToHashCode();
    }
}
