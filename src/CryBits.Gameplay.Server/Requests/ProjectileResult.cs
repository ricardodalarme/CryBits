using CryBits.Contracts.Movement;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Server.Requests;

/// <summary>
/// What happened to one projectile shot, reported by the projectile system to the feature that launched it.
/// </summary>
/// <param name="Shooter">The entity whose casting held the shot.</param>
/// <param name="Source">The spell or weapon identity that launched it.</param>
/// <param name="Target">The character hit, or <see cref="EntityHandle.None"/> when the shot ended without a hit.</param>
/// <param name="At">Where the shot ended, or <see langword="default"/> when it hit a character.</param>
public readonly record struct ProjectileResult(EntityHandle Shooter, Guid Source, EntityHandle Target, Position At);
