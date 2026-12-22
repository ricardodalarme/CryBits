# ADR-028: `CryBits.Simulation.Movement` namespace shadows the `Movement` component

**Status:** accepted · 2026-10-23

The assembly/namespace `CryBits.Simulation.Movement` and the component type
`CryBits.Simulation.Contracts.Components.Movement` share a name. Inside any
`CryBits.Simulation.*` file the namespace segment wins, so the component cannot
be referenced unqualified. Consumers must alias it:

```csharp
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
```

The assembly is not renamed: it is part of the target architecture. W4-G,
W8-C, and future system code must use the alias.
