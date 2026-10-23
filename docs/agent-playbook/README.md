# Agent Playbook

The binding contract is [`AGENTS.md`](../../AGENTS.md). This directory expands it
with the rules an agent needs to make correct decisions without re-reading the
entire target specification.

| Document | Use |
|---|---|
| [`architecture-rules.md`](architecture-rules.md) | Project DAG, layer boundaries, invariants, review checklist. |
| [`coding-patterns.md`](coding-patterns.md) | Canonical C# patterns for target code. |
| [`testing-and-review.md`](testing-and-review.md) | Gates, test requirements, review rubric, evidence. |
| [`../implementation/WORK-BREAKDOWN.md`](../implementation/WORK-BREAKDOWN.md) | Epics and package acceptance criteria. |
| [`../implementation/STATUS.md`](../implementation/STATUS.md) | What is ready, blocked, or merged. |

## Role map

| Role | Owns | Must not |
|---|---|---|
| Orchestrator | Lane planning, dispatch, review reconciliation, rebase/ff merge, STATUS updates. | Implement a package in the main checkout. |
| Engine implementer | One bounded work package in one worktree. | Change scope, shared files, or architecture. |
| Boundary reviewer | Read-only audit of boundaries, invariants, tests, determinism. | Edit code. |
| Editors engineer | Avalonia + Skia editors, content workspace, publish flow. | Depend on server internals or mutate live content. |
| Legacy analyzer | Read-only SFML→MonoGame mapping for `src/legacy/**`. | Analyze or edit target projects. |
| Designer | UI/UX direction and visual implementation. | Change engine architecture or simulation behavior. |

## Escalation

- API or design ambiguity → orchestrator, then `@oracle`.
- Library behavior → `@librarian`.
- Repeated test failure after two focused attempts → `@oracle`.
- Security, data integrity, or protocol compatibility → `@oracle` before merge.
