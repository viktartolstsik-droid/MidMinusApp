namespace GraphQL;

public sealed class FrontendCorsOptions
{
    public const string SectionName = "Cors";

    public string[] Origins { get; set; } = [];
}
