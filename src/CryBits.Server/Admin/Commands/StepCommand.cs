using System.Globalization;
using CryBits.Core.Results;
using CryBits.Server.Options;
using CryBits.Server.Ticking;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Admin.Commands;

/// <summary>Runs ticks of a paused development server.</summary>
internal sealed class StepCommand : TickCommandHandler
{
    public StepCommand(ITickControl? tickControl = null, IOptions<ServerOptions>? options = null)
        : base(tickControl, options) { }

    public override string Name => "step";

    protected override async Task<Result<AdminResult>> RunAsync(
        ITickControl tick,
        AdminCommand command,
        CancellationToken cancellationToken
    )
    {
        if (
            command.Arguments.Count != 1
            || !int.TryParse(command.Arguments[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
            || ticks <= 0
        )
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError("Give the positive number of ticks to step: step <ticks>.")
            );
        }

        var last = await tick.StepAsync(ticks, cancellationToken).ConfigureAwait(false);
        return Result<AdminResult>.Ok(
            new AdminResult(
                "Development server stepped.",
                new Dictionary<string, string>
                {
                    ["ticks"] = ticks.ToString(CultureInfo.InvariantCulture),
                    ["tick"] = last.Value.ToString(CultureInfo.InvariantCulture),
                }
            )
        );
    }
}
