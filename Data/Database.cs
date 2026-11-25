using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace TestingBot.Data;

public sealed class Database
{
    private readonly string _connectionString;

    public Database(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("Default") ?? "Data Source=testing.db";
    }

    public SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    public void Initialize()
    {
        using var connection = CreateConnection();
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "database", "schema.sql");
        var schema = File.ReadAllText(schemaPath);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = schema;
            command.ExecuteNonQuery();
        }

        SeedData.EnsureSeeded(connection);
    }
}
