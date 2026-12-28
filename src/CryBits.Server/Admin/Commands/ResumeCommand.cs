using System.Globalization;
using CryBits.Core.Results;
using CryBits.Server.Ticking;

namespace CryBits.Server.Admin.Commands;

/// <summary>Lets a paused development server run.</summary>
internal sealed class ResumeCommand : TickCommandHandler
{
    public ResumeCommand(ITickControl? tickControl, bool development)
        : base(tickControl, development) { }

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
