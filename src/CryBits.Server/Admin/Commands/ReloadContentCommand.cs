using System.Globalization;
using CryBits.Core.Results;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Commands;

/// <summary>Loads the game bundle again.</summary>
internal sealed class ReloadContentCommand : AdminCommandHandler
{
    private readonly ContentHost? _content;
    private readonly IContentReloadSource? _reloadSource;

    public ReloadContentCommand(ContentHost? content = null, IContentReloadSource? reloadSource = null)
    {
        _content = content;
        _reloadSource = reloadSource;
    }

    public override string Name => "reload-content";

    public override bool IsStrongAction => true;

    public override AdminPermission Permission => AdminPermission.ReloadContent;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        ReloadContentAsync(cancellationToken);

    private async Task<Result<AdminResult>> ReloadContentAsync(CancellationToken cancellationToken)
    {
        if (_content is null || _reloadSource is null)
        {
            return Result<AdminResult>.Fail(AdminErrors.ReloadUnavailableError("Content reload is not configured."));
        }

        var previous = _content.ContentRevision;
        var loaded = await _reloadSource.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result<AdminResult>.Fail(
                loaded.Error.Code == AdminErrors.ReloadUnavailable
                    ? loaded.Error
                    : AdminErrors.ReloadFailedError(loaded.Error.Message)
            );
        }

        _content.Change(loaded.Value);
        var current = loaded.Value.Revision;
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["previousRevision"] = previous.Value.ToString("D", CultureInfo.InvariantCulture),
            ["revision"] = current.Value.ToString("D", CultureInfo.InvariantCulture),
            ["contentReady"] = _content.IsContentReady.ToString(CultureInfo.InvariantCulture),
            ["changed"] = (!previous.Equals(current)).ToString(CultureInfo.InvariantCulture),
        };
        return Result<AdminResult>.Ok(
            new AdminResult(
                $"Reloaded content revision '{current.Value:D}'; it goes live at the next tick boundary and players join again.",
                values
            )
        );
    }
}
