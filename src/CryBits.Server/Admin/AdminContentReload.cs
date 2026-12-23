using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Results;
using CryBits.Simulation.Effects;
using CryBits.Server.Composition;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Admin;

/// <summary>Loads a replacement live content snapshot for an administrative reload.</summary>
/// <remarks>
/// Loading and validation happen off the tick. The service only returns a fully loaded, validated snapshot;
/// the caller publishes it through the content readiness state, so a failed load leaves the old content in
/// place.
/// </remarks>
public interface IContentReloadSource
{
    /// <summary>Loads and validates the content bundle from the configured game folder.</summary>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>The validated snapshot, or a stable failure.</returns>
    Task<Result<ContentSnapshot>> LoadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Loads the server's compiled game bundle and module definitions again.</summary>
public sealed class GameContentReloadSource : IContentReloadSource
{
    private readonly string? _gameFolder;
    private readonly GameModel? _model;
    private readonly EffectRegistry? _effects;
    private readonly ILogger<GameContentReloadSource>? _logger;

    /// <summary>Creates the reload source.</summary>
    /// <param name="gameFolder">The configured game folder, or blank when no game is served.</param>
    /// <param name="model">The frozen module model, or <see langword="null"/> for the engine alone.</param>
    /// <param name="effects">The effect registry, or <see langword="null"/> for built-ins.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for none.</param>
    public GameContentReloadSource(
        string? gameFolder,
        GameModel? model = null,
        EffectRegistry? effects = null,
        ILogger<GameContentReloadSource>? logger = null)
    {
        _gameFolder = gameFolder;
        _model = model;
        _effects = effects;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<Result<ContentSnapshot>> LoadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(_gameFolder))
        {
            return Task.FromResult(
                Result<ContentSnapshot>.Fail(
                    AdminErrors.ReloadUnavailableError("No game folder is configured to reload.")));
        }

        try
        {
            ContentSnapshot snapshot = GameContent.Load(_gameFolder, _effects ?? EffectRegistry.BuiltIn);
            if (_model is not null)
            {
                DefinitionSet definitions = _model.LoadDefinitions(_gameFolder, snapshot.Definitions);
                snapshot = snapshot.WithDefinitions(definitions);
            }

            return Task.FromResult(Result<ContentSnapshot>.Ok(snapshot));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger?.LogWarning(exception, "Reloading content from {GameFolder} failed.", _gameFolder);
            return Task.FromResult(
                Result<ContentSnapshot>.Fail(AdminErrors.ReloadFailedError(exception.Message)));
        }
    }
}
