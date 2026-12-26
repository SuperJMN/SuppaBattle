using System.Collections.ObjectModel;
using System.Globalization;

namespace SuppaBattle.Core;

public enum PropertyValueKind
{
    Number,
    String,
    Boolean,
}

public readonly struct PropertyValue : IEquatable<PropertyValue>
{
    private readonly decimal numberValue;
    private readonly string? stringValue;
    private readonly bool booleanValue;

    private PropertyValue(decimal value)
    {
        Kind = PropertyValueKind.Number;
        numberValue = value;
        stringValue = null;
        booleanValue = false;
    }

    private PropertyValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Kind = PropertyValueKind.String;
        numberValue = 0m;
        stringValue = value;
        booleanValue = false;
    }

    private PropertyValue(bool value)
    {
        Kind = PropertyValueKind.Boolean;
        numberValue = 0m;
        stringValue = null;
        booleanValue = value;
    }

    public PropertyValueKind Kind { get; }

    public decimal NumberValue => Kind == PropertyValueKind.Number
        ? numberValue
        : throw new InvalidOperationException($"Property value has kind '{Kind}', not '{PropertyValueKind.Number}'.");

    public string StringValue => Kind == PropertyValueKind.String
        ? stringValue ?? string.Empty
        : throw new InvalidOperationException($"Property value has kind '{Kind}', not '{PropertyValueKind.String}'.");

    public bool BooleanValue => Kind == PropertyValueKind.Boolean
        ? booleanValue
        : throw new InvalidOperationException($"Property value has kind '{Kind}', not '{PropertyValueKind.Boolean}'.");

    public static PropertyValue FromNumber(decimal value) => new(value);

    public static PropertyValue FromString(string value) => new(value);

    public static PropertyValue FromBoolean(bool value) => new(value);

    public static implicit operator PropertyValue(decimal value) => FromNumber(value);

    public static implicit operator PropertyValue(int value) => FromNumber(value);

    public static implicit operator PropertyValue(string value) => FromString(value);

    public static implicit operator PropertyValue(bool value) => FromBoolean(value);

    public bool TryGetNumber(out decimal value)
    {
        if (Kind == PropertyValueKind.Number)
        {
            value = numberValue;
            return true;
        }

        value = 0m;
        return false;
    }

    public bool TryGetString(out string value)
    {
        if (Kind == PropertyValueKind.String)
        {
            value = stringValue ?? string.Empty;
            return true;
        }

        value = string.Empty;
        return false;
    }

    public bool TryGetBoolean(out bool value)
    {
        if (Kind == PropertyValueKind.Boolean)
        {
            value = booleanValue;
            return true;
        }

        value = false;
        return false;
    }

    public bool Equals(PropertyValue other) => Equals(other, StringComparison.Ordinal);

    public bool Equals(PropertyValue other, StringComparison stringComparison)
    {
        if (Kind != other.Kind)
        {
            return false;
        }

        return Kind switch
        {
            PropertyValueKind.Number => numberValue == other.numberValue,
            PropertyValueKind.String => string.Equals(stringValue ?? string.Empty, other.stringValue ?? string.Empty, stringComparison),
            PropertyValueKind.Boolean => booleanValue == other.booleanValue,
            _ => false,
        };
    }

    public override bool Equals(object? obj) => obj is PropertyValue other && Equals(other);

    public override int GetHashCode()
    {
        return Kind switch
        {
            PropertyValueKind.Number => HashCode.Combine(Kind, numberValue),
            PropertyValueKind.String => HashCode.Combine(Kind, StringComparer.Ordinal.GetHashCode(stringValue ?? string.Empty)),
            PropertyValueKind.Boolean => HashCode.Combine(Kind, booleanValue),
            _ => 0,
        };
    }

    public static bool operator ==(PropertyValue left, PropertyValue right) => left.Equals(right);

    public static bool operator !=(PropertyValue left, PropertyValue right) => !left.Equals(right);

    public override string ToString()
    {
        return Kind switch
        {
            PropertyValueKind.Number => numberValue.ToString(CultureInfo.InvariantCulture),
            PropertyValueKind.String => stringValue ?? string.Empty,
            PropertyValueKind.Boolean => booleanValue ? "true" : "false",
            _ => string.Empty,
        };
    }
}

internal static class PropertyBag
{
    public static IReadOnlyDictionary<string, PropertyValue> Empty { get; } =
        new ReadOnlyDictionary<string, PropertyValue>(new Dictionary<string, PropertyValue>(StringComparer.OrdinalIgnoreCase));

    public static IReadOnlyDictionary<string, PropertyValue> CopyReadOnly(
        IReadOnlyDictionary<string, PropertyValue>? source,
        string paramName)
    {
        if (source is null || source.Count == 0)
        {
            return Empty;
        }

        var copy = new Dictionary<string, PropertyValue>(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            var normalizedKey = RulesetDefinition.RequireId(key, paramName);
            if (!copy.TryAdd(normalizedKey, value))
            {
                throw new ArgumentException($"Duplicate key '{key}' in {paramName}.", paramName);
            }
        }

        return new ReadOnlyDictionary<string, PropertyValue>(copy);
    }

    public static Dictionary<string, PropertyValue> CopyMutable(
        IReadOnlyDictionary<string, PropertyValue>? source,
        string paramName)
    {
        if (source is null || source.Count == 0)
        {
            return new Dictionary<string, PropertyValue>(StringComparer.OrdinalIgnoreCase);
        }

        var copy = new Dictionary<string, PropertyValue>(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            var normalizedKey = RulesetDefinition.RequireId(key, paramName);
            if (!copy.TryAdd(normalizedKey, value))
            {
                throw new ArgumentException($"Duplicate key '{key}' in {paramName}.", paramName);
            }
        }

        return copy;
    }
}
