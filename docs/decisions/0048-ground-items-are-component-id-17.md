# ADR-048: Ground items are component id 17

**Status:** accepted · 2026-10-24

W4-H could not represent a dropped item; W3-A's component set stopped at 16.
W4-I adds the minimal unmanaged component:

```csharp
public readonly struct GroundItem
{
    public readonly ContentId<ItemDefinition> Item;
    public readonly int Amount;
    public readonly long DespawnTick;
}
```

It is registered as `ComponentId.GroundItem = 17` in `ComponentSchemaCatalog`
and mirrored as id 17 in `CryBits.Protocol.Snapshots.SnapshotComponentId`
(contiguous, `Highest = 17`), with the protocol mirror goldens updated
deliberately. W5-D's decoder already tolerates unknown maskable ids 17..64, so
older clients drop the body instead of rejecting the snapshot; the server must
not emit id 17 to a build that has not declared it (encoder strictness).

Drop/pickup become real: drop removes the stack and spawns the ground entity in
one tick; pickup validates range/space/stack and moves atomically. The
`DropUnavailable`/`PickupUnavailable` rejection constants are removed.
