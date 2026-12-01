using Npgsql;

namespace Processor;

public sealed class PostgresOptions
{
    public const string SectionName = "Postgres";

    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 5432;

    public string Database { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    // Bounds both /ready and the pause before the next migration attempt.
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(5);

    public string ConnectionString => new NpgsqlConnectionStringBuilder
    {
        Host = Host,
        Port = Port,
        Database = Database,
        Username = UserName,
        Password = Password,
        Timeout = Math.Max(1, (int)Math.Ceiling(ConnectTimeout.TotalSeconds)),
    }.ConnectionString;
}
