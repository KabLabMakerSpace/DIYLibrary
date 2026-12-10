using DIYLibrary.Web.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Web.Data;

public interface IDbConnectionFactory
{
    string DatabasePath { get; }

    Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default);
}

public sealed class DbConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _walGate = new(1, 1);
    private volatile bool _walReady;

    public DbConnectionFactory(IOptions<LibraryOptions> options, IHostEnvironment environment)
    {
        SqliteTypeHandlers.Register();
        var path = AppPaths.Resolve(options.Value.DatabasePath, environment.ContentRootPath);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        DatabasePath = path;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true
        }.ConnectionString;
    }

    public string DatabasePath { get; }

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        // foreign_keys, busy_timeout, and synchronous are per connection.
        // NORMAL with WAL is the SQLite recommendation for a device that can lose
        // power: a crash cannot corrupt the file, and a checkout does not wait on
        // an fsync of the microSD for every scan. journal_mode is persistent, so
        // it is applied once instead of on every open (that pragma takes a lock).
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                PRAGMA foreign_keys = ON;
                PRAGMA busy_timeout = 5000;
                PRAGMA synchronous = NORMAL;
                PRAGMA temp_store = MEMORY;
                PRAGMA cache_size = -8000;
                """;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        if (!_walReady)
        {
            await _walGate.WaitAsync(cancellationToken);
            try
            {
                if (!_walReady)
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = "PRAGMA journal_mode = WAL;";
                    _ = await command.ExecuteScalarAsync(cancellationToken);
                    _walReady = true;
                }
            }
            finally
            {
                _walGate.Release();
            }
        }

        return connection;
    }
}

public static class AppPaths
{
    public static string Resolve(string path, string contentRoot)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("A filesystem path is required.");
        }

        return Path.IsPathRooted(path) ? path : Path.Combine(contentRoot, path);
    }
}
