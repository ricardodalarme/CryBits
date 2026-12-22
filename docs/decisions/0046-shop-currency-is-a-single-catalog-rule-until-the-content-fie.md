# ADR-046: Shop currency is a single catalog rule until the content field lands

**Status:** accepted · 2026-10-23

`ShopDefinition` has no `CurrencyId`. Until it does, exactly one
`ItemKind.Currency` definition in the catalog is the medium of exchange; zero or
several makes every buy/sell reject with `InvalidState`. This rule must be
validated by the content compiler (W2-D follow-up); it cannot be left as an XML
remark only.

`ShopRules` is reserved: `ShopItem` already carries authored buy/sell prices, so
applying the per-mille multipliers would double-scale them. The accepted values
are `GameRules.Default.Shops` (buy 1000, sell 500); any other value is a content
validation error until a package deliberately changes the pricing model. Phrase
the rule against the default, not against "identity" (sell is not 1000).
