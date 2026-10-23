using Microsoft.EntityFrameworkCore.Design;

namespace CryBits.Persistence.EntityFrameworkCore.DesignTime;

/// <summary>
/// Creates a <see cref="SqliteCryBitsDbContext"/> for <c>dotnet ef</c>.
/// </summary>
/// <remarks>
/// The design-time database file is never created: migrations are generated from the model.
/// </remarks>
public sealed class SqliteCryBitsDbContextFactory : IDesignTimeDbContextFactory<SqliteCryBitsDbContext>
{
    private const string DesignTimeConnectionString = "Data Source=crybits.design.db";

    /// <inheritdoc />
    public SqliteCryBitsDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("CRYBITS_SQLITE_DESIGN") ??
            DesignTimeConnectionString;
        return new SqliteCryBitsDbContext(
            SqliteCryBitsDbContext.BuildOptions(connectionString));
    }
}
