using CryBits.Client.Events;
using CryBits.Client.Session;
using CryBits.Content.Definitions;
using CryBits.Networking.Messages;
using CryBits.Server.Admin;

namespace CryBits.EndToEnd.Tests;

/// <summary>Two real clients and a real server exercise the staff role flow end to end.</summary>
public sealed partial class OnlineTwoPlayerTests
{
    [Fact]
    public async Task A_helper_assigned_by_content_mutes_reports_and_refuses_a_disallowed_command()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession helper = server.Client();
        await using LiveClientSession target = server.Client();

        await JoinAsync(helper, "helper_account", "Selene", ct);
        await JoinAsync(target, "target_account", "Bram", ct);
        await WaitUntilAsync(() => Sees(helper, target) && Sees(target, helper), () => helper.Pump() + target.Pump(), ct);

        StaffRoleDefinition helperRole = server.Content.Definitions.StaffRoles.All
            .ToArray()
            .Single(role => string.Equals(role.Mark, "[Helper]", StringComparison.Ordinal));
        var assigned = await server.Admin.ExecuteAsync(
            new AdminCommand("assign-role", ["helper_account", helperRole.Id.Value.ToString("D")]),
            ct);
        Assert.True(assigned.IsSuccess, assigned.IsFailure ? assigned.Error.Message : null);

        ClientEventReader helperEvents = helper.Runtime.Events.Subscribe();
        ClientEventReader targetEvents = target.Runtime.Events.Subscribe();
        var helperLines = new List<string>();
        var targetLines = new List<string>();
        var targetRaised = new List<ClientEvent>();

        int PumpBoth()
        {
            int pumped = helper.Pump() + target.Pump();
            while (helperEvents.TryRead(out ClientEvent helperEvent))
            {
                if (helperEvent is ChatRaised)
                {
                    helperLines.Add(helperEvent.Message ?? string.Empty);
                }
            }

            while (targetEvents.TryRead(out ClientEvent targetEvent))
            {
                targetRaised.Add(targetEvent);
                if (targetEvent is ChatRaised)
                {
                    targetLines.Add(targetEvent.Message ?? string.Empty);
                }
            }

            return pumped;
        }

        await WaitUntilAsync(
            () => Self(helper).Profile is { Mark: "[Helper]" },
            PumpBoth,
            ct);

        AssertOk(await helper.Commands.SendModerationCommandAsync(
            AdminActionKind.Mute,
            "Bram",
            "spam chat",
            "1h",
            ct));
        await WaitUntilAsync(
            () => helperLines.Any(line => line.Contains("Muted", StringComparison.OrdinalIgnoreCase)
                && line.Contains("spam chat", StringComparison.OrdinalIgnoreCase)),
            PumpBoth,
            ct);

        AssertOk(await target.Commands.SendChatAsync("hello there", ct));
        await WaitUntilAsync(
            () => targetRaised.Any(raised => raised is CommandRejectedRaised
                && raised.Detail == (int)CryBits.Contracts.Common.CommandRejectionReason.Muted),
            PumpBoth,
            ct);

        AssertOk(await target.Commands.SendAdminCommandAsync(
            AdminActionKind.Report,
            "Selene",
            "rude in chat",
            cancellationToken: ct));
        await WaitUntilAsync(
            () => targetLines.Any(line => line.Contains("report was sent", StringComparison.OrdinalIgnoreCase)),
            PumpBoth,
            ct);

        AssertOk(await helper.Commands.SendAdminCommandAsync(
            AdminActionKind.Reports,
            string.Empty,
            string.Empty,
            Guid.Empty,
            1,
            10,
            ct));
        await WaitUntilAsync(
            () => helperLines.Any(line => line.Contains("Selene", StringComparison.Ordinal)
                && line.Contains("rude in chat", StringComparison.Ordinal)),
            PumpBoth,
            ct);

        AssertOk(await helper.Commands.SendModerationCommandAsync(
            AdminActionKind.Ban,
            "Bram",
            "rude",
            "1h",
            ct));
        await WaitUntilAsync(
            () => helperLines.Any(line => line.Contains("not allowed", StringComparison.OrdinalIgnoreCase)
                && line.Contains("ban", StringComparison.OrdinalIgnoreCase)),
            PumpBoth,
            ct);
    }
}
