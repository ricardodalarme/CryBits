# ADR-045: Equipment modifiers feed every derived stat through one path

**Status:** accepted · 2026-10-23

Equipment attribute modifiers affect derived max vitals **and** effective
combat strength/endurance. `DerivedVitals.TryRecompute` and the combat
`StrengthOf`/`EnduranceOf` helpers must use the same derivation
(class base + allocated stats + equipment). A level-up must read
`EquipmentState` and call the equipment-aware overload; the class-only overload
is removed so the omission cannot recur.
