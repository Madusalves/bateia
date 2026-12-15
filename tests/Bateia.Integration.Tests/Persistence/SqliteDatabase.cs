using Bateia.Infra.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Bateia.Integration.Tests.Persistence;

/// <summary>A real SQLite database in memory, created by the migrations. It lives as long as its connection.</summary>
internal sealed class SqliteDatabase : IAsyncDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    private SqliteDatabase()
    {
    }

    public static async Task<SqliteDatabase> CreateAsync(CancellationToken cancellationToken)
    {
        var database = new SqliteDatabase();
        await database._connection.OpenAsync(cancellationToken);

        await using var db = database.NewContext();
        await db.Database.MigrateAsync(cancellationToken);
        return database;
    }

    /// <summary>A new context sees only what was committed, like a restarted process.</summary>
    public BateiaDbContext NewContext() =>
        new(new DbContextOptionsBuilder<BateiaDbContext>().UseSqlite(_connection).Options);

    public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = _connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
