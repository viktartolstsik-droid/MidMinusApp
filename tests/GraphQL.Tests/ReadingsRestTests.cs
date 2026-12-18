using System.Net;
using System.Text.Json;

namespace GraphQL.Tests;

public sealed class ReadingsRestTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task LocationAndPm25_ReturnsTheSamePageAsGraphQL()
    {
        var first = await GetAsync(
            "/api/readings?location=kitchen&type=air_quality.pm25&limit=1");
        Assert.Equal(2, first.GetProperty("totalCount").GetInt32());
        Assert.True(first.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean());
        var firstNode = first.GetProperty("nodes").EnumerateArray().Single();
        Assert.Equal("kitchen", firstNode.GetProperty("location").GetString());
        Assert.Equal("air_quality.pm25", firstNode.GetProperty("type").GetString());
        Assert.Equal("kitchen:air_quality.pm25", firstNode.GetProperty("sourceId").GetString());
        Assert.Equal(12.25m, firstNode.GetProperty("value").GetDecimal());
        Assert.Equal(PostgresFixture.NewerAt, firstNode.GetProperty("ingestedAt").GetDateTimeOffset());

        var cursor = first.GetProperty("pageInfo").GetProperty("endCursor").GetString();
        var second = await GetAsync(
            "/api/readings?location=kitchen&type=air_quality.pm25&limit=1&after=" + Uri.EscapeDataString(cursor!));
        Assert.Equal(2, second.GetProperty("totalCount").GetInt32());
        Assert.False(second.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean());
        var secondNode = second.GetProperty("nodes").EnumerateArray().Single();
        Assert.Equal(11.5m, secondNode.GetProperty("value").GetDecimal());
        Assert.Equal(PostgresFixture.OlderAt, secondNode.GetProperty("ingestedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Cursor_WalksEveryRowOnce_WhenTimestampsMatch()
    {
        var seen = new List<Guid>();
        string? cursor = null;
        for (var page = 0; page < 4; page++)
        {
            var path = cursor is null
                ? "/api/readings?limit=1"
                : "/api/readings?limit=1&after=" + Uri.EscapeDataString(cursor);
            var body = await GetAsync(path);
            Assert.Equal(4, body.GetProperty("totalCount").GetInt32());
            Assert.Equal(page < 3, body.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean());
            seen.Add(body.GetProperty("nodes").EnumerateArray().Single().GetProperty("id").GetGuid());
            cursor = body.GetProperty("pageInfo").GetProperty("endCursor").GetString();
        }

        Assert.Equal(4, seen.Distinct().Count());
        var done = await GetAsync("/api/readings?limit=1&after=" + Uri.EscapeDataString(cursor!));
        Assert.Empty(done.GetProperty("nodes").EnumerateArray());
        Assert.False(done.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean());
    }

    [Fact]
    public async Task Latest_ReturnsNewestRowOfEachLocationAndType()
    {
        var rows = (await GetAsync("/api/readings/latest")).EnumerateArray().ToList();
        Assert.Equal(
            [
                ("hall", "air_quality.pm25", 3m),
                ("kitchen", "air_quality.co2", 800m),
                ("kitchen", "air_quality.pm25", 12.25m),
            ],
            rows.Select(row => (
                row.GetProperty("location").GetString(),
                row.GetProperty("type").GetString(),
                row.GetProperty("value").GetDecimal())));

        var kitchen = (await GetAsync("/api/readings/latest?location=kitchen")).EnumerateArray().ToList();
        Assert.Equal(2, kitchen.Count);
        Assert.All(kitchen, row => Assert.Equal("kitchen", row.GetProperty("location").GetString()));
    }

    [Fact]
    public async Task LimitAboveMax_AndReversedWindow_AreRejected()
    {
        var limit = await postgres.RestClient.GetAsync("/api/readings?limit=101");
        Assert.Equal(HttpStatusCode.BadRequest, limit.StatusCode);
        Assert.Contains("100", await limit.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var window = await postgres.RestClient.GetAsync(
            "/api/readings?from=2026-06-02T00:00:00Z&to=2026-06-01T00:00:00Z");
        Assert.Equal(HttpStatusCode.BadRequest, window.StatusCode);
        Assert.Contains(ReadingsQuery.FromAfterToMessage, await window.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        foreach (var ticks in new[] { -1L, DateTimeOffset.MaxValue.UtcTicks + 1 })
        {
            var cursor = Convert.ToBase64String(
                System.Text.Encoding.UTF8.GetBytes($"{ticks:x16}{Guid.Empty:N}"));
            var malformed = await postgres.RestClient.GetAsync(
                "/api/readings?after=" + Uri.EscapeDataString(cursor));
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
            Assert.Contains("after is not a cursor", await malformed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task GraphQL_AllowsOnlyTheFrontendOrigin()
    {
        var allowed = await PreflightAsync("http://localhost:3000");
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        Assert.Equal("http://localhost:3000", allowed.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal(
            "content-type",
            allowed.Headers.GetValues("Access-Control-Allow-Headers").Single(),
            StringComparer.OrdinalIgnoreCase);
        var methods = allowed.Headers.GetValues("Access-Control-Allow-Methods").Single();
        Assert.Contains("GET", methods, StringComparison.Ordinal);
        Assert.Contains("POST", methods, StringComparison.Ordinal);
        Assert.DoesNotContain("PUT", methods, StringComparison.Ordinal);
        Assert.False(allowed.Headers.Contains("Access-Control-Allow-Credentials"));

        var denied = await PreflightAsync("http://localhost:9999");
        Assert.False(denied.Headers.Contains("Access-Control-Allow-Origin"));
    }

    private Task<HttpResponseMessage> PreflightAsync(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/graphql");
        request.Headers.TryAddWithoutValidation("Origin", origin);
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "content-type");
        return postgres.RestClient.SendAsync(request);
    }

    private async Task<JsonElement> GetAsync(string path)
    {
        var response = await postgres.RestClient.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }
}

public sealed class AggregationRestTests(AggregationFixture postgres) : IClassFixture<AggregationFixture>
{
    [Fact]
    public async Task ByLocationAndByType_MatchTheGraphQLFixture()
    {
        var window = "from=2026-06-01T10:00:00Z&to=2026-06-01T11:30:00Z";
        var byLocation = (await GetAsync($"/api/aggregations/by-location?{window}&type=air_quality.pm25"))
            .EnumerateArray()
            .ToList();
        var kitchen = byLocation.Single(row => row.GetProperty("location").GetString() == "kitchen");
        Assert.Equal(15.5m, kitchen.GetProperty("avg").GetDecimal());
        Assert.Equal(20m, kitchen.GetProperty("latestValue").GetDecimal());
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 11, 15, 0, TimeSpan.Zero), kitchen.GetProperty("latestAt").GetDateTimeOffset());

        var byType = (await GetAsync($"/api/aggregations/by-type?{window}")).EnumerateArray().ToList();
        var co2 = byType.Single(row => row.GetProperty("type").GetString() == "air_quality.co2");
        var pm25 = byType.Single(row => row.GetProperty("type").GetString() == "air_quality.pm25");
        Assert.Equal(2, co2.GetProperty("count").GetInt32());
        Assert.Equal(500m, co2.GetProperty("avg").GetDecimal());
        Assert.Equal(600m, co2.GetProperty("latestValue").GetDecimal());
        Assert.Equal(6, pm25.GetProperty("count").GetInt32());
        Assert.Equal(12m, pm25.GetProperty("avg").GetDecimal());
    }

    [Fact]
    public async Task SameInstant_WithADifferentOffset_ReturnsTheSameAverage()
    {
        var utc = await Co2Average("from=2026-06-01T10:00:00Z&to=2026-06-01T11:30:00Z");
        var plus = await Co2Average(
            "from=" + Uri.EscapeDataString("2026-06-01T13:00:00+03:00")
            + "&to=" + Uri.EscapeDataString("2026-06-01T14:30:00+03:00"));
        Assert.Equal(500m, utc);
        Assert.Equal(utc, plus);
    }

    [Fact]
    public async Task WindowLongerThanAYear_IsRejected()
    {
        foreach (var path in new[] { "/api/aggregations/by-location", "/api/aggregations/by-type" })
        {
            var response = await postgres.RestClient.GetAsync(
                $"{path}?from=2000-01-01T00:00:00Z&to=2100-01-01T00:00:00Z");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("366", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ReversedWindow_IsRejected()
    {
        var response = await postgres.RestClient.GetAsync(
            "/api/aggregations/by-type?from=2026-06-02T00:00:00Z&to=2026-06-01T00:00:00Z");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(ReadingsQuery.FromAfterToMessage, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private async Task<decimal> Co2Average(string query)
    {
        var rows = (await GetAsync("/api/aggregations/by-type?" + query)).EnumerateArray();
        return rows.Single(row => row.GetProperty("type").GetString() == "air_quality.co2").GetProperty("avg").GetDecimal();
    }

    private async Task<JsonElement> GetAsync(string path)
    {
        var response = await postgres.RestClient.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }
}
