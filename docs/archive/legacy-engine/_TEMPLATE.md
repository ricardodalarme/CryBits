# Documentation Template & Rules

You are documenting an existing, working codebase. The audience is an AI (or senior engineer) who has **never seen the repo** and must be able to perform a full architectural restructuring of it **without reading every source file first**. Optimize for that reader.

## Hard rules

1. **Describe what IS, not what should be.** No recommendations, no "this is bad", no "consider refactoring". Neutral, factual, complete.
2. **Every claim must be verifiable.** Prefer concrete identifiers: type names, method names, and `path:line` citations. Example: `WorldHost.Tick()` at `src/CryBits.Host/Core/WorldHost.cs:45`.
3. **No invented behavior.** If you did not read it, do not state it. If something is ambiguous, say "unclear from source" and cite what exists.
4. **Be exhaustive about structure.** The reader must be able to enumerate every type and every file in your scope and know its role.
5. **Write in Markdown.** Use headings, tables, and fenced code blocks for signatures/pseudocode.
6. **Do not modify any source file.** You only create/edit the one markdown file you were assigned.
7. **Do not summarize loosely.** If a subsystem has 12 systems, list all 12 with their execution order and what each does.
8. **Record cross-project coupling explicitly.** Any `using CryBits.X` that crosses a project boundary is architectural information. Note where a project reaches into another project's internals.

## Required document structure

Use this exact section order. Omit a section only if genuinely empty, and write `_None._` rather than deleting it.

```
# <Subsystem Name>

## 1. Purpose & Scope
2–6 sentences. What this subsystem is responsible for, and what it explicitly is not
responsible for. Name the projects/folders covered.

## 2. Position in the Architecture
Where it sits in the dependency graph (what it references, what references it), and which
runtime process(es) it runs in (server, client, editors, launcher, embedded/offline host).

## 3. Key Concepts & Vocabulary
Table: Term | Definition | Where defined (`path:line`).
Include any domain vocabulary a newcomer cannot guess (e.g. "chunk", "Tier", "intent", "funnel").

## 4. Directory & File Map
Table of every file in scope: File | Lines | Responsibility.
Group by folder. Include one-line descriptions that are specific, not generic
("Rotates NPC sprite frame indices" not "handles NPC logic").

## 5. Core Types
For each significant type: fully-qualified name, kind (class/record/struct/enum/interface),
key members with signatures, and its role. Include constructors that do work.

## 6. Execution Model / Control Flow
How execution enters and leaves this subsystem. Threads, timers, event loops, callback
registration. Include the ordered sequence of steps with citations. Diagrams in ASCII are
welcome and encouraged for flows and state machines.

## 7. Data Model
Persisted/transmitted/in-memory shapes this subsystem owns. Include field-level tables when
they are meaningful. Note serialization attributes and their consequences
(MemoryPack ids, JSON converters, DB columns).

## 8. Contracts & Boundaries
Public API surface other subsystems depend on. Interfaces implemented/provided. Events raised
or consumed. What is internal vs public. Note `InternalsVisibleTo`. Note leakage
(e.g. a "library" type that exposes SFML/Avalonia/LiteNetLib types in its public signature).

## 9. Configuration & Tunables
Config files, environment, constants, magic numbers, ports, paths, timeouts, tick rates.
Table: Setting | Location | Default | Effect.

## 10. Extension Points
Where new content, systems, packets, intents, commands, editors, or UI elements are added.
Give the concrete checklist a developer follows to add one.

## 11. Cross-Cutting Observations
Purely factual notes that a restructurer needs. Examples:
- duplicated logic between two files (cite both)
- two parallel representations of the same concept
- dead/unused code (cite where it is unreferenced)
- implicit ordering dependencies between systems
- state that is mutated from multiple places
- places where a boundary is violated
Do NOT phrase as criticism; phrase as "X and Y both compute Z (`a.cs:12`, `b.cs:40`)".
Put this section LAST.

## 12. Open Questions
Things the source does not answer, and what file would answer them.
```

## Depth calibration

- A 500-line subsystem → roughly 250–500 lines of documentation.
- A 3,000-line subsystem → roughly 600–1000 lines of documentation.
- A 7,000-line subsystem → roughly 1000–1600 lines of documentation.
Never pad. Depth comes from enumerating real files/types/orderings, not prose.

## Style

- Third person, present tense: "The dispatcher resolves…".
- Tables over bullet lists when the data is tabular.
- Quote real signatures in ` ```csharp ` blocks when signature details matter.
- Never use headings deeper than `####`.
- Keep a single H1 (`#`) per document.
