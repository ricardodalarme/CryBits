using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;
using CryBits.Core.Collections;
using CryBits.Gameplay.Shared.Characters;

namespace CryBits.Gameplay.Server.Events;

internal sealed class LookCommandHandler : IEventCommandHandler<LookCommand>
{
    public EventCommandResult Run(in EventCommandContext context, LookCommand command)
    {
        var world = context.World;
        var actor = context.Actor;
        if (
            world.Has<PlayerProfile>(actor)
            && world.Has<Appearance>(actor)
            && context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(actor).Class, out var owner)
            && owner.TryGetLook(command.Look.Value, out _)
            && world.Read<Appearance>(actor).Look != command.Look
        )
        {
            using var write = world.Write<Appearance>(actor);
            write.Value = write.Value with { Look = command.Look };
        }

        return EventCommandResult.Next;
    }
}

internal sealed class TitleCommandHandler : IEventCommandHandler<TitleCommand>
{
    public EventCommandResult Run(in EventCommandContext context, TitleCommand command)
    {
        EventCharacterStyle.Rename(in context, title: command.Title, color: null);
        return EventCommandResult.Next;
    }
}

internal sealed class NameColorCommandHandler : IEventCommandHandler<NameColorCommand>
{
    public EventCommandResult Run(in EventCommandContext context, NameColorCommand command)
    {
        var packed = command.Color is { } tint ? 0xFF000000u | ((uint)tint.R << 16) | ((uint)tint.G << 8) | tint.B : 0u;
        EventCharacterStyle.Rename(in context, title: null, packed);
        return EventCommandResult.Next;
    }
}

internal static class EventCharacterStyle
{
    // A null argument leaves that part as it is. Variables remember it with the character.
    internal static void Rename(in EventCommandContext context, LocalizationKey? title, uint? color)
    {
        var world = context.World;
        var actor = context.Actor;
        if (!world.Components.TryGet<NameStyle>(out _) || !world.Has<NameStyle>(actor))
        {
            return;
        }

        var next = world.Read<NameStyle>(actor);
        if (title is { } words)
        {
            next = next with { Title = FixedString64.From(words.Value ?? string.Empty) };
        }

        if (color is { } tint)
        {
            next = next with { Color = tint };
        }

        if (next != world.Read<NameStyle>(actor))
        {
            using var write = world.Write<NameStyle>(actor);
            write.Value = next;
        }
    }
}
