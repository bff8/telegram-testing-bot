using Microsoft.Extensions.Configuration;
using Npgsql;

namespace TestingBot.Data;

public sealed class Database
{
    private readonly string _connectionString;

    public Database(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Не задана строка подключения к PostgreSQL.");
    }

    public NpgsqlConnection CreateConnection()
    {
        var connection = new NpgsqlConnection(_connectionString);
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
