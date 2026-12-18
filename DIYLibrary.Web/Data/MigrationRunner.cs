using System.Reflection;
using Dapper;

namespace DIYLibrary.Web.Data;

public sealed class MigrationRunner
{
    private const string Marker = ".Migrations.";
    private readonly IDbConnectionFactory _db;
    private readonly ILogger<MigrationRunner> _logger;

    public MigrationRunner(IDbConnectionFactory db, ILogger<MigrationRunner> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task ApplyAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            CREATE TABLE IF NOT EXISTS SchemaVersions (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ScriptName TEXT NOT NULL UNIQUE,
                AppliedAt TEXT NOT NULL
            );
            """,
            cancellationToken: cancellationToken));

        var applied = (await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT ScriptName FROM SchemaVersions",
            cancellationToken: cancellationToken))).ToHashSet(StringComparer.Ordinal);

        var assembly = typeof(MigrationRunner).Assembly;
        var scripts = assembly.GetManifestResourceNames()
            .Where(name => name.Contains(Marker, StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .Select(name => (Name: name, Script: ScriptName(name)))
            .OrderBy(pair => pair.Script, StringComparer.Ordinal)
            .ToList();

        if (scripts.Count == 0)
        {
            throw new InvalidOperationException("No SQL migrations were embedded in the web assembly.");
        }

        // A table rebuild (needed to drop a UNIQUE column) cannot drop the old
        // table while foreign keys are enforced, and PRAGMA foreign_keys cannot
        // change inside a transaction. Turn enforcement off for the script, then
        // reject the migration if it leaves a broken reference.
        await connection.ExecuteAsync(new CommandDefinition(
            "PRAGMA foreign_keys = OFF;",
            cancellationToken: cancellationToken));
        try
        {
            foreach (var (resourceName, scriptName) in scripts)
            {
                if (applied.Contains(scriptName))
                {
                    continue;
                }

                await using var stream = assembly.GetManifestResourceStream(resourceName)
                    ?? throw new InvalidOperationException($"Missing migration resource {resourceName}.");
                using var reader = new StreamReader(stream);
                var sql = await reader.ReadToEndAsync(cancellationToken);

                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                await connection.ExecuteAsync(new CommandDefinition(sql, transaction: transaction, cancellationToken: cancellationToken));
                var violations = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                    "SELECT COUNT(*) FROM pragma_foreign_key_check;",
                    transaction: transaction,
                    cancellationToken: cancellationToken));
                if (violations > 0)
                {
                    throw new InvalidOperationException($"Migration {scriptName} left {violations} foreign key violation(s).");
                }

                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO SchemaVersions (ScriptName, AppliedAt)
                    VALUES (@scriptName, @appliedAt)
                    """,
                    new { scriptName, appliedAt = DateTimeOffset.UtcNow.ToString("O") },
                    transaction,
                    cancellationToken: cancellationToken));
                await transaction.CommitAsync(cancellationToken);
                _logger.LogInformation("Applied migration {Script}.", scriptName);
            }
        }
        finally
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "PRAGMA foreign_keys = ON;",
                cancellationToken: cancellationToken));
        }
    }

    private static string ScriptName(string resourceName)
    {
        var index = resourceName.LastIndexOf(Marker, StringComparison.Ordinal);
        return resourceName[(index + Marker.Length)..];
    }
}
