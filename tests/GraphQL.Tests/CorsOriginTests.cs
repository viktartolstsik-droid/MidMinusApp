namespace GraphQL.Tests;

public sealed class CorsOriginTests
{
    [Theory]
    [InlineData("http://localhost:3000", true)]
    [InlineData("https://dashboard.example", true)]
    [InlineData("http://localhost:3000/", false)]
    [InlineData("http://localhost:3000/?x", false)]
    [InlineData("http://localhost:3000?x", false)]
    [InlineData("http://localhost:3000/graphql", false)]
    [InlineData("http://localhost:3000#x", false)]
    [InlineData("http://user:pass@localhost:3000", false)]
    [InlineData("ftp://localhost:3000", false)]
    [InlineData("", false)]
    [InlineData("localhost:3000", false)]
    public void Origin_MustBeSchemeHostAndOptionalPort(string origin, bool allowed)
    {
        Assert.Equal(allowed, FrontendCorsOptions.IsExactHttpOrigin(origin));
    }
}
