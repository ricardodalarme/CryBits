using CryBits.Content.Pipeline;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Workspace.Publishing;

/// <summary>
/// The host port that turns a validated workspace draft into a compiled content bundle.
/// </summary>
/// <remarks>
/// <para>
/// The workspace is pure: it has no file roots, no content service, and no compiler configuration, so
/// it cannot call <see cref="ContentCompiler.Compile(ContentCompileRequest)"/> itself. The editor or
/// content host implements this port by staging the draft, running W2-F against the host's authoring
/// roots, and returning the compile result unchanged.
/// </para>
/// <para>
/// The port receives a <see cref="CandidateDraft"/>, which carries both the materialized snapshot and
/// the draft UI documents. The workspace validates the snapshot before it calls the port, so an
/// implementation only runs for drafts with no validation error. The port must not promote, upload, or
/// otherwise publish anything; the workspace never does either.
/// </para>
/// </remarks>
public interface ICandidateCompiler
{
    /// <summary>Compiles one validated draft into a candidate bundle.</summary>
    /// <param name="draft">The materialized, validation-clean draft, including its UI documents.</param>
    /// <param name="revision">The candidate revision the caller assigned. It is never empty.</param>
    /// <returns>The compile result, including bundle hash, diagnostics, and revision.</returns>
    ContentCompileResult Compile(CandidateDraft draft, ContentRevision revision);
}
