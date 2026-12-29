using System.Globalization;
using CryBits.Core.Results;
using CryBits.Server.Options;
using CryBits.Server.Ticking;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Admin.Commands;

/// <summary>Lets a paused development server run.</summary>
internal sealed class ResumeCommand : TickCommandHandler
{
    public ResumeCommand(ITickControl? tickControl = null, IOptions<ServerOptions>? options = null)
        : base(tickControl, options) { }

    public override string Name => "resume";

    protected override Task<Result<AdminResult>> RunAsync(
        ITickControl tick,
        AdminCommand command,
        CancellationToken cancellationToken
    )
    {
        tick.Resume();
        return Task.FromResult(
            Result<AdminResult>.Ok(
                new AdminResult(
                    "Development server resumed.",
                    new Dictionary<string, string>
                    {
                        ["tick"] = tick.LastTick.Value.ToString(CultureInfo.InvariantCulture),
                    }
                )
            )
        );
    }
}
