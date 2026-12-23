using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using CryBits.Client.Interface;
using CryBits.Content.Definitions;
using CryBits.Rendering.Views;

namespace CryBits.Client;

/// <summary>
/// <c>--agent stdio</c>: takes one command per line on standard input and, once the window has settled,
/// answers with one line of JSON that describes what is on screen. Only the program that started the
/// window can write to it.
/// </summary>
internal sealed partial class CryBitsGame
{
    /// <summary>What every answer line starts with, so other output is not mistaken for one.</summary>
    private const string ReplyMarker = "@agent ";

    private const double SettleSeconds = 0.35;

    private readonly ConcurrentQueue<string?> _requests = new();
    private bool _answering;
    private string? _rejected;
    private double _settled;

    private void StartAgent()
    {
        if (!_options.Agent)
        {
            return;
        }

        var reader = new Thread(() =>
        {
            string? line;
            do
            {
                line = Console.In.ReadLine();
                _requests.Enqueue(line);
            }
            while (line is not null);
        })
        {
            IsBackground = true,
        };
        reader.Start();
    }

    private void ServeAgent(double seconds)
    {
        if (!_options.Agent || _script is null)
        {
            return;
        }

        if (_answering)
        {
            _settled = _script.Idle ? _settled + seconds : 0;
            if (_settled >= SettleSeconds)
            {
                Answer(_rejected ?? _script.Failure);
                _answering = false;
            }

            return;
        }

        if (!_requests.TryDequeue(out var request))
        {
            return;
        }

        // The pipe closed: whoever started the window is gone.
        if (request is null)
        {
            Exit();
            return;
        }

        _answering = true;
        _settled = 0;
        _rejected = null;
        try
        {
            if (request != "look")
            {
                _script.Add(request);
            }
        }
        catch (FormatException exception)
        {
            _rejected = exception.Message;
        }
    }

    private void Answer(string? failure)
    {
        var width = GraphicsDevice.Viewport.Width;
        var height = GraphicsDevice.Viewport.Height;
        var nodes = _interface.Inspect(InterfaceScale);
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"screen {_interface.ScreenName}, window {width}x{height}")
            .AppendLine();
        DescribeWorld(text);
        text.AppendLine("interface:").Append(UiReport.Describe(nodes));
        var problems = UiReport.Problems(nodes, width, height);
        if (problems.Count > 0)
        {
            text.AppendLine("layout problems:");
            foreach (var problem in problems)
            {
                text.Append("  ").AppendLine(problem);
            }
        }

        var reply = new JsonObject { ["error"] = failure, ["text"] = text.ToString() };
        Console.Out.WriteLine(ReplyMarker + reply.ToJsonString());
        Console.Out.Flush();
    }

    private void DescribeWorld(StringBuilder text)
    {
        if (_screens.Screen != "Hud" || _screens.Player is not { } self)
        {
            return;
        }

        var tile = self.Position.Tile;
        text.Append(CultureInfo.InvariantCulture, $"you are at tile {tile.X},{tile.Y} with {self.Vitals.Hp}/{self.Vitals.MaxHp} hp")
            .AppendLine();
        var content = _graph.Game.Snapshot;
        foreach (ReplicaEntity entity in _graph.World.Entities
            .Where(entity => entity.Key != self.Key)
            .OrderBy(entity => Math.Abs(entity.Position.Tile.X - tile.X) + Math.Abs(entity.Position.Tile.Y - tile.Y))
            .Take(15))
        {
            var name = entity.Npc is { } npc && content.Definitions.Npcs.TryGet(npc, out NpcDefinition? definition)
                ? content.Localization.Get(definition.Name)
                : entity.GroundItem is { } ground && content.Definitions.Items.TryGet(ground.Item, out ItemDefinition? item)
                    ? content.Localization.Get(item.Name)
                    : entity.Profile?.Name ?? entity.Kind.ToString();
            text.Append(CultureInfo.InvariantCulture, $"  {entity.Kind} {name}: {entity.Position.Tile.X - tile.X} right, {entity.Position.Tile.Y - tile.Y} down")
                .AppendLine();
        }
    }
}
