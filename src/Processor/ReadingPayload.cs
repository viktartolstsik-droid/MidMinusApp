using System.Globalization;
using System.Text.Json;
using Contracts;

namespace Processor;

public static class ReadingPayload
{
    public const int SourceIdMaxLength = 255;
    public const int LocationMaxLength = 100;
    public const int TypeMaxLength = 50;
    public const int UnitMaxLength = 20;

    // Missing required fields deserialize as empty defaults, and 0 is a valid motion value,
    // so presence is checked on the JSON object before the message is accepted.
    public static bool TryRead(ReadOnlySpan<byte> utf8, out RawReadingMessage? message)
    {
        message = null;
        try
        {
            using var document = JsonDocument.Parse(utf8.ToArray());
            if (!HasRequiredFields(document.RootElement))
            {
                return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }

        message = JsonSerializer.Deserialize<RawReadingMessage>(utf8, RawReadingTransport.JsonOptions);
        return message is not null;
    }

    private static bool HasRequiredFields(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        return HasMessageId(root)
            && HasIngestedAt(root)
            && HasText(root, "sourceId", SourceIdMaxLength)
            && HasText(root, "location", LocationMaxLength)
            && HasText(root, "type", TypeMaxLength)
            && HasValue(root)
            && HasUnit(root);
    }

    private static bool HasMessageId(JsonElement root)
    {
        return root.TryGetProperty("messageId", out var property)
            && property.ValueKind == JsonValueKind.String
            && Guid.TryParse(property.GetString(), out var messageId)
            && messageId != Guid.Empty;
    }

    private static bool HasIngestedAt(JsonElement root)
    {
        return root.TryGetProperty("ingestedAt", out var property)
            && property.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(
                property.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out _);
    }

    private static bool HasText(JsonElement root, string name, int maxLength)
    {
        if (!root.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var text = property.GetString();
        return !string.IsNullOrWhiteSpace(text) && text.Length <= maxLength;
    }

    private static bool HasValue(JsonElement root)
    {
        return root.TryGetProperty("value", out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetDecimal(out _);
    }

    private static bool HasUnit(JsonElement root)
    {
        if (!root.TryGetProperty("unit", out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var text = property.GetString();
        return text is not null && text.Length <= UnitMaxLength;
    }
}
