---
name: building-editor
description: Builds the CryBits desktop editor and content pipeline with Avalonia, the Nox theme, docking panels, the property grid, Skia maps, workspace edits with undo, validation and the content compiler. Use when changing src/CryBits.Editor, src/CryBits.Content*, map or definition editing, or the game folder format.
---

# Building the editor

Read `website/src/content/docs/architecture/content-and-editor.md` and
[ADR-085](../../../docs/decisions/0085-the-editor-uses-nox.md). The user is a game maker who may
never have written code.

## Boundaries

- The editor edits files in a game folder. It never reaches the server, protocol, simulation
  or database, and never loads MonoGame.
- `CryBits.Content` has no file I/O. The same compiler runs in the editor, server and CI.
- Definitions are immutable. Every change is a `WorkspaceEdit` applied through
  `IProjectSession.Apply(edit, coalesceWithPrevious)`, so undo always works. `ProjectSession`,
  in `CryBits.Content.Pipeline`, is the one editing session: the editor and the agent tools use it.

## Views

- Avalonia with compiled bindings (`x:DataType`) and `Nox.Avalonia`. No colours in views: use
  theme resources.
- Panels are `Dock.Avalonia` documents and tools. Layout belongs to the user, not the game.
- Keep view models small: one per panel.
- Long work runs in the background, can be cancelled and shows progress.
- Maps are drawn with Skia from the shared draw list. Draw only what is visible.

## Forms and the property grid

Definition forms render `[Form]` fields with the view models in `Panels/Definitions/Fields`; a
kind is registered in `Panels/Definitions/Kinds` (ADR-085). Map settings use the property grid.
Both show immutable records through one `ICustomTypeDescriptor` adapter:

- `GetValue` reads the current record. `SetValue` creates a `WorkspaceEdit`. The record is
  never changed in place.
- Refresh after undo, redo and changes on disk.
- The grid's own undo is off. Edits of one drag or one typed word are joined.
- References use pickers with search and a picture, never a text box for an id.
- Set category, display name, description and range from the definition's metadata.

## For the user

- A problem says what is wrong, where, and how to fix it, and a click goes there.
- Never lose work: keep unsaved changes after a crash, and ask before replacing a file that
  changed on disk.
- Every action is possible with the keyboard. Every control has an automation name.

## Prove it

Use headless tests through the existing `AvaloniaTestHost`: change, undo, save, reopen and
compare. Take a picture at 1440x900 and look for cut-off controls. Dropdowns need Nox with the
named overlay layer; see E08-11.

## Use the editor from an agent

`crybits mcp` drives the real editor without a window in its own process over a private pipe.
The tools are `editor_open_project`, `editor_snapshot`, `editor_click`, `editor_type`,
`editor_choose`, `editor_press_key`, `editor_scroll`, `editor_wait_for`, `editor_picture` and
`editor_close`. Every action waits until the editor is idle and returns only what changed; an
error names the control as not found, disabled or hidden. A control's snapshot name is stable
between calls. Open a throwaway copy of the game folder when testing edits, and look at the
picture before reporting (E17-01, ADR-084).

A question from the editor (overwrite outside changes, delete a file) is answered "no" and the call
fails with it; repeat `editor_click` or `editor_press_key` with `confirm=true` to say yes.
