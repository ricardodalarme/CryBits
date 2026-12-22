# CryBits Engine Rewrite — Implementation Program

This directory is the operating system for the rewrite described by
[`target-architecture.md`](target-architecture.md). The target specification is
the design authority. This program tracks how it is delivered.

The binding agent contract is [`AGENTS.md`](../../../AGENTS.md). It applies to every
worktree, subagent, and contributor.

## Documents

| File | Purpose |
|---|---|
| [`target-architecture.md`](target-architecture.md) | Accepted target architecture (the "what"). |
| [`WORK-BREAKDOWN.md`](WORK-BREAKDOWN.md) | Epics, work packages, dependencies, acceptance criteria. |
| [`STATUS.md`](STATUS.md) | Live ledger. Single source of truth for what is done, in flight, or blocked. |
| [`REVIEW-LOG.md`](REVIEW-LOG.md) | Reviewer verdicts, remediation outcomes, and integration SHAs. |
| [`PARITY.md`](PARITY.md) | Functional parity matrix from legacy areas to target packages. |
| [`decisions/`](../../decisions/README.md) | Architecture and delivery decisions (ADR-style). |
| [`CONVENTIONS.md`](CONVENTIONS.md) | Branch, commit, code, and review rules. |
| [`PIPELINE.md`](PIPELINE.md) | Exact lane → review → rebase → fast-forward merge workflow. |
| [`work-packages/`](work-packages/) | Detailed specs for individual work packages. |

## Delivery model

The legacy engine stays buildable in `src/legacy/` while the target engine is
built additively in `src/` under the canonical `CryBits.*` names. Main is
always green. Each work package lands on main through a rebased, fast-forward
merge; there are no merge commits.

```
main ──●──●──────────●──────────●──────────────▶
        \            /          /
         lane A ────┘          /
         lane B ──────────────┘
```

Every lane:

1. is created from `main` in `.slim/worktrees/<slug>`;
2. owns a disjoint set of files;
3. builds and tests inside its worktree;
4. is reviewed by a specialist and the orchestrator;
5. is rebased onto `main`, gated again, and fast-forwarded.

## Current focus

Wave 1 — foundations:

- W1-A: Core identity, math, and time primitives.
- W1-B: Core determinism, collections, results, hashing, diagnostics.
- W2: immutable content model.
- W3: simulation contracts and deterministic movement.

See [`STATUS.md`](STATUS.md) for the authoritative state.

## Non-negotiables

The invariants in the target specification (§7) are enforced incrementally by
`tests/CryBits.Tests.Architecture`. A lane that violates a boundary is rejected
even if it compiles.
