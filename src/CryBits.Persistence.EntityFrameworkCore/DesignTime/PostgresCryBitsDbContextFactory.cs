using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CryBits.Persistence.EntityFrameworkCore.DesignTime;

/// <summary>
/// Creates a <see cref="PostgresCryBitsDbContext"/> for <c>dotnet ef</c>.
/// </summary>
/// <remarks>
/// The connection string is only a design-time placeholder: migrations are generated from the model
/// and no database is contacted.
/// </remarks>
public sealed class PostgresCryBitsDbContextFactory : IDesignTimeDbContextFactory<PostgresCryBitsDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=localhost;Database=crybits_design;Username=crybits;Password=crybits";

    /// <inheritdoc />
    public PostgresCryBitsDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("CRYBITS_POSTGRES_DESIGN") ??
            DesignTimeConnectionString;
        return new PostgresCryBitsDbContext(
            PostgresCryBitsDbContext.BuildOptions(connectionString));
    }
}
