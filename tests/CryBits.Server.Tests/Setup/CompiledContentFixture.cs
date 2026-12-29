using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;

namespace CryBits.Server.Tests.Setup;

/// <summary>
/// A minimal authoring workspace compiled into a real content bundle for end-to-end agent tests.
/// </summary>
/// <remarks>
/// The fixture authors only the mandatory rules document, so it compiles into a bundle with every
/// section present and empty catalogs, and its rules equal <see cref="CryBits.Content.Rules.GameRules.Default"/>.
/// That is enough to prove the production decode path without duplicating a full content catalog in the
/// server tests. The files live in a unique temporary directory that is deleted on dispose.
/// </remarks>
internal sealed class CompiledContentFixture : IDisposable
{
    /// <summary>The revision the fixture bundle declares.</summary>
    internal static readonly ContentRevision Revision = new(Guid.Parse("12121212-0000-0000-0000-000000000012"));

    private const string RulesJson = /*lang=json,strict*/
        """
        {
          "fallbackLocale": "en",
          "movement": {
            "walkUnitsPerTick": 64,
            "runUnitsPerTick": 128,
            "diagonalCostNumerator": 3,
            "diagonalCostDenominator": 2
          },
          "combat": {
            "baseDamage": 10,
            "defenseScale": 1,
            "criticalChancePerMille": 50,
            "criticalMultiplierPerMille": 1500,
            "attackWindUpTicks": 0,
            "attackHitTicks": 1,
            "attackRecoveryTicks": 22,
            "attackRangeTiles": 1
          },
          "vitals": {
            "regenIntervalTicks": 30,
            "hpPerRegen": 1,
            "mpPerRegen": 1
          },
          "progression": {
            "baseExperience": 100,
            "experienceGrowthPerMille": 150,
            "maxLevel": 99,
            "statPointsPerLevel": 3,
            "partySharePercent": 100
          },
          "loot": {
            "globalChanceMultiplierPerMille": 1000
          },
          "shops": {
            "buyMultiplierPerMille": 1000,
            "sellMultiplierPerMille": 500
          }
        }
        """;

    private readonly string _root;

    private CompiledContentFixture(string root)
    {
        _root = root;
    }

    /// <summary>The authoring root directory.</summary>
    internal string AuthoringRoot => Path.Combine(_root, "content");

    /// <summary>Creates a temporary authoring workspace.</summary>
    /// <returns>The fixture, which deletes itself on dispose.</returns>
    internal static CompiledContentFixture Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "crybits-w7g-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "content"));
        Directory.CreateDirectory(Path.Combine(root, "assets"));
        File.WriteAllText(Path.Combine(root, "content", "rules.json"), RulesJson);
        return new CompiledContentFixture(root);
    }

    /// <summary>Compiles the fixture into bundle bytes.</summary>
    /// <returns>The bundle bytes and the schema identity the compiler recorded.</returns>
    /// <exception cref="InvalidOperationException">The fixture does not compile.</exception>
    internal (byte[] Bytes, ContentHash SchemaHash) Compile()
    {
        var output = Path.Combine(_root, "out", "content.cbz");
        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                AuthoringRoot,
                Path.Combine(_root, "assets"),
                Revision,
                ContentSchemaVersion.Current,
                Strict: true,
                output,
                Effects: RpgShared.Model.Effects
            )
        );

        if (!result.Success || string.IsNullOrEmpty(result.BundlePath))
        {
            var diagnostics = string.Join(
                Environment.NewLine,
                result.Diagnostics.Select(static diagnostic =>
                    $"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}"
                )
            );
            throw new InvalidOperationException(
                "The content fixture does not compile." + Environment.NewLine + diagnostics
            );
        }

        return (File.ReadAllBytes(result.BundlePath), result.SchemaHash);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temporary directory is not a test failure.
        }
    }
}
