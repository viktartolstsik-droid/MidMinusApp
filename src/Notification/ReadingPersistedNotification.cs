using System.Globalization;
using System.Text.Json;

namespace Notification;

public sealed record ReadingPersistedNotification(
    Guid ReadingId,
    string Location,
    string Type,
    decimal Value,
    string? Unit,
    DateTimeOffset? RecordedAt)
{
    // 0 is a valid motion value, so a missing "value" cannot be told apart from a default decimal.
    public static bool TryRead(JsonElement root, out ReadingPersistedNotification? notification)
    {
        notification = null;
        if (root.ValueKind != JsonValueKind.Object
            || !TryReadingId(root, out var readingId)
            || !TryText(root, "location", out var location)
            || !TryText(root, "type", out var type)
            || !TryValue(root, out var value)
            || !TryUnit(root, out var unit)
            || !TryRecordedAt(root, out var recordedAt))
        {
            return false;
        }

        notification = new ReadingPersistedNotification(readingId, location, type, value, unit, recordedAt);
        return true;
    }

    private static bool TryReadingId(JsonElement root, out Guid readingId)
    {
        readingId = Guid.Empty;
        return root.TryGetProperty("readingId", out var property)
            && property.ValueKind == JsonValueKind.String
            && Guid.TryParse(property.GetString(), out readingId)
            && readingId != Guid.Empty;
    }

    private static bool TryText(JsonElement root, string name, out string text)
    {
        text = string.Empty;
        if (!root.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var value = property.GetString();
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        text = value;
        return true;
    }

    private static bool TryValue(JsonElement root, out decimal value)
    {
        value = 0;
        return root.TryGetProperty("value", out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetDecimal(out value);
    }

    private static bool TryUnit(JsonElement root, out string? unit)
    {
        unit = null;
        if (!root.TryGetProperty("unit", out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        unit = property.GetString();
        return unit is not null;
    }

    private static bool TryRecordedAt(JsonElement root, out DateTimeOffset? recordedAt)
    {
        recordedAt = null;
        if (!root.TryGetProperty("recordedAt", out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.String
            || !DateTimeOffset.TryParse(
                property.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed))
        {
            return false;
        }

        recordedAt = parsed;
        return true;
    }
}
