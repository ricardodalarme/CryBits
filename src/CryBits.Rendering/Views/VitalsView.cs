namespace CryBits.Presentation.Views;

/// <summary>
/// The presentation view of an entity's health and mana pools.
/// </summary>
/// <remarks>
/// The maximums travel with the currents because they change with level, attributes, and equipment.
/// A view is therefore replaced wholesale and never patched against a cached maximum.
/// </remarks>
/// <param name="Hp">The current health points.</param>
/// <param name="Mp">The current mana points.</param>
/// <param name="MaxHp">The maximum health points.</param>
/// <param name="MaxMp">The maximum mana points.</param>
public readonly record struct VitalsView(int Hp, int Mp, int MaxHp, int MaxMp)
{
    /// <summary>The empty pool used before vitals are replicated.</summary>
    public static readonly VitalsView Zero = new(0, 0, 0, 0);

    /// <summary>Gets a value in <c>0..1</c> scaled to <paramref name="scale"/> for a health bar.</summary>
    /// <param name="scale">The width of the bar in pixels; must be positive.</param>
    /// <returns>
    /// The filled width in <c>0..scale</c>, or zero when there is no capacity yet.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="scale"/> is not positive.</exception>
    public int HealthBarWidth(int scale)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);

        if (MaxHp <= 0)
        {
            return 0;
        }

        var filled = (long)Hp * scale / MaxHp;
        return (int)Math.Clamp(filled, 0L, scale);
    }
}
