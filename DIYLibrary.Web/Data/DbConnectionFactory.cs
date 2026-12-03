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
    private readonly LibraryOptions _options;
    private readonly string _contentRoot;

    public DbConnectionFactory(IOptions<LibraryOptions> options, IHostEnvironment environment)
    {
        _options = options.Value;
        _contentRoot = environment.ContentRootPath;
        SqliteTypeHandlers.Register();
    }

    public string DatabasePath
    {
        get
        {
            var path = AppPaths.Resolve(_options.DatabasePath, _contentRoot);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            return path;
        }
    }

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };

        var connection = new SqliteConnection(builder.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        foreach (var pragma in new[]
        {
            "PRAGMA foreign_keys = ON;",
            "PRAGMA busy_timeout = 5000;",
            "PRAGMA journal_mode = WAL;"
        })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = pragma;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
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
