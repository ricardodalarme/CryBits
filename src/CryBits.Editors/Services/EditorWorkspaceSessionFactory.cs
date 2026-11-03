using CryBits.Core.Ids;

namespace CryBits.Editors.Services;

/// <summary>
/// Opens an editor workspace at a base revision.
/// </summary>
/// <remarks>
/// Opening is asynchronous because the base snapshot may be downloaded from the content service. The
/// shell owns the returned session and disposes it when it opens another workspace or shuts down.
/// </remarks>
public interface IEditorWorkspaceSessionFactory
{
    /// <summary>Opens a workspace at a base revision.</summary>
    /// <param name="baseRevision">The revision to open, or <see cref="ContentRevision.Empty"/> for live.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The opened session.</returns>
    /// <exception cref="EditorContentServiceException">The base snapshot cannot be read.</exception>
    Task<IEditorWorkspaceSession> OpenAsync(ContentRevision baseRevision, CancellationToken ct = default);
}

/// <summary>
/// The composition-root factory that opens a session through the content service gateway.
/// </summary>
public sealed class EditorWorkspaceSessionFactory : IEditorWorkspaceSessionFactory
{
    private readonly IContentServiceGateway _gateway;
    private readonly EditorShellOptions _options;
    private readonly IAssetPayloadStore _payloads;

    /// <summary>Creates the factory.</summary>
    /// <param name="gateway">The content service gateway.</param>
    /// <param name="options">The shell options that carry the audit identity.</param>
    /// <param name="payloads">
    /// The editor-owned asset payload store the sessions upload from. The composition root owns the single
    /// instance shared with the Tilesets module.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public EditorWorkspaceSessionFactory(
        IContentServiceGateway gateway,
        EditorShellOptions options,
        IAssetPayloadStore payloads)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(payloads);

        _gateway = gateway;
        _options = options;
        _payloads = payloads;
    }

    /// <inheritdoc />
    public async Task<IEditorWorkspaceSession> OpenAsync(
        ContentRevision baseRevision,
        CancellationToken ct = default)
    {
        var snapshot = await _gateway.OpenBaseAsync(baseRevision, ct).ConfigureAwait(false);
        return new EditorWorkspaceSession(snapshot, _gateway, _options.AuditIdentity, _payloads);
    }
}
