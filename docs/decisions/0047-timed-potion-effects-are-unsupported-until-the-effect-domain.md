# ADR-047: Timed potion effects are unsupported until the effect domain lands

**Status:** accepted · 2026-10-23

No persistent-effect component exists. `PotionEffect.DurationTicks > 0` would
collapse to an instant application, which is a silent balance change. Content
must author `DurationTicks = 0`; W2-D adds a validation error for non-zero
durations, and the effect domain (W4-I/later) owns the replacement.
