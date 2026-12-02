using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Contracts;

namespace Processor.Tests;

public sealed class ReadingPayloadTests
{
    private static readonly DateTimeOffset IngestedAt = new(2026, 11, 30, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CompleteMessage_IsAccepted()
    {
        var message = Sample(value: 0m);

        Assert.True(ReadingPayload.TryRead(Serialize(message), out var read));
        Assert.Equal(message.MessageId, read!.MessageId);
        Assert.Equal(message.SourceId, read.SourceId);
        Assert.Equal(0m, read.Value);
        Assert.Null(read.Unit);
    }

    [Theory]
    [InlineData("messageId")]
    [InlineData("ingestedAt")]
    [InlineData("sourceId")]
    [InlineData("location")]
    [InlineData("type")]
    [InlineData("value")]
    public void MissingRequiredField_IsRejected(string field)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(Sample(value: 1m), RawReadingTransport.JsonOptions))!.AsObject();
        node.Remove(field);

        Assert.False(ReadingPayload.TryRead(Encoding.UTF8.GetBytes(node.ToJsonString()), out _));
    }

    [Fact]
    public void EmptySourceId_IsRejected()
    {
        Assert.False(ReadingPayload.TryRead(Serialize(Sample(value: 1m) with { SourceId = "  " }), out _));
    }

    [Fact]
    public void SourceIdLongerThanColumn_IsRejected()
    {
        var sourceId = new string('a', ReadingPayload.SourceIdMaxLength + 1);

        Assert.False(ReadingPayload.TryRead(Serialize(Sample(value: 1m) with { SourceId = sourceId }), out _));
    }

    [Fact]
    public void ValueAsText_IsRejected()
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(Sample(value: 1m), RawReadingTransport.JsonOptions))!.AsObject();
        node["value"] = "1";

        Assert.False(ReadingPayload.TryRead(Encoding.UTF8.GetBytes(node.ToJsonString()), out _));
    }

    [Fact]
    public void UnreadableJson_IsRejected()
    {
        Assert.False(ReadingPayload.TryRead("not-json"u8, out _));
    }

    private static RawReadingMessage Sample(decimal value) => new(
        MessageId: Guid.NewGuid(),
        IngestedAt: IngestedAt,
        SourceId: "Kitchen:motion",
        Location: "Kitchen",
        Type: "motion",
        Value: value,
        Unit: null,
        RawPayload: null);

    private static byte[] Serialize(RawReadingMessage message) =>
        JsonSerializer.SerializeToUtf8Bytes(message, RawReadingTransport.JsonOptions);
}
