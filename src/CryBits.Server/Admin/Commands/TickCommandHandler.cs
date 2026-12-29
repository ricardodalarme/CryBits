using CryBits.Core.Results;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Options;
using CryBits.Server.Ticking;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Admin.Commands;

/// <summary>A command of a development server that controls the tick.</summary>
internal abstract class TickCommandHandler : AdminCommandHandler
{
    private readonly bool _development;
    private readonly ITickControl? _tickControl;

    protected TickCommandHandler(ITickControl? tickControl = null, IOptions<ServerOptions>? options = null)
    {
        _tickControl = tickControl;
        _development = options?.Value.Development ?? false;
    }

    public sealed override AdminPermission Permission => AdminPermission.Development;

    public sealed override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        if (!_development)
        {
            return Task.FromResult(
                Result<AdminResult>.Fail(
                    AdminErrors.DevelopmentOnlyError("Pausing and stepping are only available on a development server.")
                )
            );
        }

        if (_tickControl is null)
        {
            return Task.FromResult(
                Result<AdminResult>.Fail(AdminErrors.UnavailableError("The development tick control is not available."))
            );
        }

        return RunAsync(_tickControl, command, cancellationToken);
    }

    protected abstract Task<Result<AdminResult>> RunAsync(
        ITickControl tick,
        AdminCommand command,
        CancellationToken cancellationToken
    );
}
