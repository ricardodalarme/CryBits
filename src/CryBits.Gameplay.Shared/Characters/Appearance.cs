using System.Buffers;
using System.Buffers.Binary;
using System.Text.Json.Nodes;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Components;

namespace CryBits.Gameplay.Shared.Characters;

/// <summary>
/// The renderable avatar description of an entity.
/// </summary>
/// <remarks>
/// The component is pure presentation data: it carries the legacy sprite asset plus the palette and body
/// lookups a client needs to draw the entity, and the chosen look identity. When <see cref="Look"/> is
/// set the client composes the look's layers and any visible equipment from content; <see cref="Sprite"/>
/// remains the fallback for saves, NPCs and clients that cannot resolve the look. A default value is a
/// blank avatar with <see cref="AssetId.Empty"/>, an empty look and every lookup at zero, which a
/// renderer can skip.
/// </remarks>
/// <param name="Sprite">The fallback sprite asset used to draw the avatar.</param>
/// <param name="Palette">The palette index applied to the sprite.</param>
/// <param name="Gender">The gender lookup index.</param>
/// <param name="Hair">The hair style lookup index.</param>
/// <param name="Body">The body style lookup index.</param>
/// <param name="Look">The chosen look definition identity, or empty for the fallback sprite.</param>
// Only the chosen look is saved: the rest comes from the class.
[Component("rpg.appearance", Saved = true, Version = 1, SeenBy = Audience.Everyone)]
public readonly record struct Appearance(
    AssetId Sprite,
    int Palette,
    byte Gender,
    byte Hair,
    byte Body,
    ContentId<LookDefinition> Look = default
) : ISavedForm<Appearance>, IClientCodec<Appearance>
{
    // Packed: the struct itself has a padding byte before the look.
    private const int WireSize = 39;
    private const int LookAt = WireSize - 16;

    /// <inheritdoc />
    public static void Write(IBufferWriter<byte> writer, in Appearance value, ulong parts)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var body = writer.GetSpan(WireSize);
        _ = value.Sprite.Value.TryWriteBytes(body);
        BinaryPrimitives.WriteInt32LittleEndian(body[16..], value.Palette);
        body[20] = value.Gender;
        body[21] = value.Hair;
        body[22] = value.Body;
        _ = value.Look.Value.TryWriteBytes(body[LookAt..]);
        writer.Advance(WireSize);
    }

    /// <inheritdoc />
    public static bool TryRead(ReadOnlySpan<byte> body, ref Appearance value)
    {
        if (body.Length != WireSize)
        {
            return false;
        }

        value = new Appearance(
            new AssetId(new Guid(body[..16])),
            BinaryPrimitives.ReadInt32LittleEndian(body[16..]),
            body[20],
            body[21],
            body[22],
            new ContentId<LookDefinition>(new Guid(body.Slice(LookAt, 16)))
        );
        return true;
    }

    /// <inheritdoc />
    public static string Save(in Appearance value, in SaveScope scope)
    {
        // Written even when empty: a property left out would keep its stored value.
        return new JsonObject { ["look"] = value.Look.Value }.ToJsonString();
    }

    /// <inheritdoc />
    public static Appearance Load(string data, Appearance current, in SaveScope scope)
    {
        var saved = SavedJson.Object(data);
        return saved.ContainsKey("look")
            ? current with
            {
                Look = new(Guid.Parse(SavedJson.Text(saved, "look"))),
            }
            : current;
    }
}
