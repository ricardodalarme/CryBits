using System.Globalization;
using CryBits.Core.Results;
using CryBits.Server.Ticking;

namespace CryBits.Server.Admin;

/// <summary>Stops the ticks of a development server.</summary>
internal sealed class PauseCommand : TickCommandHandler
{
    public PauseCommand(ITickControl? tickControl, bool development)
        : base(tickControl, development)
    {
    }

    public override string Name => "pause";

    protected override async Task<Result<AdminResult>> RunAsync(
        ITickControl tick, AdminCommand command, CancellationToken cancellationToken)
    {
        await tick.PauseAsync(cancellationToken).ConfigureAwait(false);
        return Result<AdminResult>.Ok(
            new AdminResult(
                "Development server paused.",
                new Dictionary<string, string>
                {
                    ["tick"] = tick.LastTick.Value.ToString(CultureInfo.InvariantCulture),
                }));
    }
}
