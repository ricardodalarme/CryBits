using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Client.World;

/// <summary>A sound a mark asks for.</summary>
/// <param name="Sound">The sound, or empty for the step sound of the map.</param>
/// <param name="Subject">Who makes it.</param>
/// <param name="At">Where.</param>
/// <param name="Wait">The seconds until it is due.</param>
internal readonly record struct MarkSound(AssetId Sound, EntityKey Subject, WorldPosition At, float Wait = 0);
