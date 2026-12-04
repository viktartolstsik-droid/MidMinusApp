extern alias GraphQLApp;

using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace GraphQL.Tests;

internal static class GatewayClient
{
    public static WebApplicationFactory<GraphQLApp::Program> Create(string connectionString, bool seed = false)
    {
        var connection = new NpgsqlConnectionStringBuilder(connectionString);
        return new WebApplicationFactory<GraphQLApp::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Postgres:Host", connection.Host);
            builder.UseSetting("Postgres:Port", connection.Port.ToString());
            builder.UseSetting("Postgres:Database", connection.Database);
            builder.UseSetting("Postgres:UserName", connection.Username);
            builder.UseSetting("Postgres:Password", connection.Password);
            if (seed)
            {
                builder.UseSetting("Seed:Enabled", "true");
            }
        });
    }
}
