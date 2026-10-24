using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CryBits.Content.Service.Persistence;

/// <summary>
/// Creates a <see cref="ContentServiceDbContext"/> for <c>dotnet ef</c>.
/// </summary>
/// <remarks>
/// The connection string is only a design-time placeholder: migrations are generated from the model
/// and no database is contacted.
/// </remarks>
public sealed class ContentServiceDbContextFactory : IDesignTimeDbContextFactory<ContentServiceDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=localhost;Database=crybits_content_design;Username=crybits;Password=crybits";

    /// <inheritdoc />
    public ContentServiceDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("CRYBITS_CONTENT_POSTGRES_DESIGN") ??
            DesignTimeConnectionString;
        var options = new DbContextOptionsBuilder<ContentServiceDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new ContentServiceDbContext(options);
    }
}
