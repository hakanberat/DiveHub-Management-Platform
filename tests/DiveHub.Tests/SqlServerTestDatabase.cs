using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using DiveHub.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DiveHub.Tests;

internal sealed class SqlServerTestDatabase : IAsyncDisposable
{
    internal const string ConnectionVariable = "DIVEHUB_SQLSERVER_TEST_CONNECTION";
    internal const string ExpectedServerVariable = "DIVEHUB_SQLSERVER_TEST_EXPECTED_SERVER";
    private const string DatabasePrefix = "DiveHubSqlIt_";
    private static readonly Regex SafeDatabaseName = new(
        "^DiveHubSqlIt_[0-9]{17}_[a-f0-9]{32}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly string adminConnectionString;
    private bool ownsDatabase;
    private int databaseId;

    private SqlServerTestDatabase(
        string adminConnectionString,
        string connectionString,
        string databaseName)
    {
        this.adminConnectionString = adminConnectionString;
        ConnectionString = connectionString;
        DatabaseName = databaseName;
    }

    public static bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable)) &&
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ExpectedServerVariable));

    public string ConnectionString { get; }

    public string DatabaseName { get; }

    public static async Task<SqlServerTestDatabase> CreateMigratedAsync(
        CancellationToken ct = default)
    {
        var database = await CreateEmptyAsync(ct);
        try
        {
            await database.MigrateAsync(null, ct);
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public static async Task<SqlServerTestDatabase> CreateEmptyAsync(
        CancellationToken ct = default)
    {
        var configured = Environment.GetEnvironmentVariable(ConnectionVariable);
        var expectedServer = Environment.GetEnvironmentVariable(ExpectedServerVariable)?.Trim();
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                $"Set {ConnectionVariable} to an explicit SQL Server test-only master connection.");
        }
        if (string.IsNullOrWhiteSpace(expectedServer))
        {
            throw new InvalidOperationException(
                $"Set {ExpectedServerVariable} to the exact SQL Server name expected for this isolated run.");
        }

        var admin = new SqlConnectionStringBuilder(configured);
        ValidateAdminConnection(admin);
        admin.InitialCatalog = "master";
        admin.ApplicationName = "DiveHub.Tests.SqlServer";
        admin.ConnectTimeout = Math.Clamp(admin.ConnectTimeout, 5, 30);

        var databaseName = DatabasePrefix +
            $"{DateTime.UtcNow:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}";
        if (!SafeDatabaseName.IsMatch(databaseName))
            throw new InvalidOperationException("Generated SQL Server test database name is unsafe.");

        var target = new SqlConnectionStringBuilder(admin.ConnectionString)
        {
            InitialCatalog = databaseName
        };
        var database = new SqlServerTestDatabase(
            admin.ConnectionString,
            target.ConnectionString,
            databaseName);

        try
        {
            await database.CreateAndValidateAsync(expectedServer, ct);
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public DiveHubDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<DiveHubDbContext>()
            .UseSqlServer(ConnectionString, sql => sql.CommandTimeout(30))
            .Options;
        return new DiveHubDbContext(options);
    }

    public async Task MigrateAsync(
        string? targetMigration,
        CancellationToken ct = default)
    {
        await using var db = CreateContext();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(targetMigration, ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (!ownsDatabase)
            return;

        using (var targetPool = new SqlConnection(ConnectionString))
            SqlConnection.ClearPool(targetPool);

        await using var connection = new SqlConnection(adminConnectionString);
        await connection.OpenAsync(CancellationToken.None);

        var currentId = await GetDatabaseIdAsync(connection, DatabaseName, CancellationToken.None);
        if (currentId is null)
        {
            ownsDatabase = false;
            return;
        }

        if (!SafeDatabaseName.IsMatch(DatabaseName) || currentId.Value != databaseId)
        {
            throw new InvalidOperationException(
                $"Refusing to drop SQL Server database because ownership changed: {DatabaseName}.");
        }

        var quoted = QuoteIdentifier(DatabaseName);
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 30;
        command.CommandText = $"ALTER DATABASE {quoted} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {quoted};";
        await command.ExecuteNonQueryAsync(CancellationToken.None);

        if (await GetDatabaseIdAsync(connection, DatabaseName, CancellationToken.None) is not null)
            throw new InvalidOperationException($"SQL Server test database cleanup failed: {DatabaseName}.");

        ownsDatabase = false;
        Console.WriteLine($"SQLSERVER_TEST_DB_DROPPED={DatabaseName}");
    }

    private static void ValidateAdminConnection(SqlConnectionStringBuilder builder)
    {
        if (string.IsNullOrWhiteSpace(builder.DataSource))
            throw new InvalidOperationException("SQL Server test connection requires an explicit server.");
        if (!string.Equals(builder.InitialCatalog, "master", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("SQL Server test connection must explicitly target master.");
        if (!string.IsNullOrWhiteSpace(builder.AttachDBFilename))
            throw new InvalidOperationException("AttachDbFilename is not allowed for SQL Server integration tests.");
        if (!builder.IntegratedSecurity &&
            (string.IsNullOrWhiteSpace(builder.UserID) || string.IsNullOrWhiteSpace(builder.Password)))
        {
            throw new InvalidOperationException(
                "SQL Server tests require Windows Authentication or explicit CI-only SQL credentials.");
        }
        if (builder.Encrypt != SqlConnectionEncryptOption.Mandatory)
            throw new InvalidOperationException("SQL Server tests require Encrypt=True.");
        if (builder.TrustServerCertificate)
            throw new InvalidOperationException("SQL Server tests require TrustServerCertificate=False.");
    }

    private async Task CreateAndValidateAsync(
        string expectedServer,
        CancellationToken ct)
    {
        await using var admin = new SqlConnection(adminConnectionString);
        await admin.OpenAsync(ct);

        await using (var identity = admin.CreateCommand())
        {
            identity.CommandText = "SELECT CONVERT(nvarchar(256), SERVERPROPERTY('ServerName')), DB_NAME(), encrypt_option FROM sys.dm_exec_connections WHERE session_id = @@SPID;";
            await using var reader = await identity.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct) ||
                !string.Equals(reader.GetString(0), expectedServer, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(reader.GetString(1), "master", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(reader.GetString(2), "TRUE", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "SQL Server test admin connection did not match the expected server, encrypted transport, and master database.");
            }
        }

        if (await GetDatabaseIdAsync(admin, DatabaseName, ct) is not null)
            throw new InvalidOperationException("Generated SQL Server test database already exists.");

        await using (var create = admin.CreateCommand())
        {
            create.CommandTimeout = 30;
            create.CommandText = $"CREATE DATABASE {QuoteIdentifier(DatabaseName)};";
            await create.ExecuteNonQueryAsync(ct);
        }

        databaseId = await GetDatabaseIdAsync(admin, DatabaseName, ct)
            ?? throw new InvalidOperationException("Created SQL Server test database could not be identified.");
        ownsDatabase = true;

        await using var target = new SqlConnection(ConnectionString);
        await target.OpenAsync(ct);
        await using var validation = target.CreateCommand();
        validation.CommandText = "SELECT DB_NAME(), encrypt_option FROM sys.dm_exec_connections WHERE session_id = @@SPID;";
        await using var targetReader = await validation.ExecuteReaderAsync(ct);
        if (!await targetReader.ReadAsync(ct) ||
            !string.Equals(targetReader.GetString(0), DatabaseName, StringComparison.Ordinal) ||
            !string.Equals(targetReader.GetString(1), "TRUE", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("SQL Server test target identity or encryption validation failed.");
        }

        Console.WriteLine($"SQLSERVER_TEST_DB_CREATED={DatabaseName};DATABASE_ID={databaseId}");
    }

    private static async Task<int?> GetDatabaseIdAsync(
        SqlConnection connection,
        string databaseName,
        CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT database_id FROM sys.databases WHERE name = @name;";
        command.Parameters.AddWithValue("@name", databaseName);
        var result = await command.ExecuteScalarAsync(ct);
        return result is null or DBNull ? null : Convert.ToInt32(result);
    }

    private static string QuoteIdentifier(string databaseName)
    {
        if (!SafeDatabaseName.IsMatch(databaseName))
            throw new InvalidOperationException("Unsafe SQL Server database identifier.");
        return $"[{databaseName}]";
    }
}

internal sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!SqlServerTestDatabase.IsConfigured)
        {
            Skip = $"Requires explicit {SqlServerTestDatabase.ConnectionVariable} and " +
                $"{SqlServerTestDatabase.ExpectedServerVariable} test configuration.";
        }
    }
}
