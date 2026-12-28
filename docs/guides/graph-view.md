# Graph view

A conversation with many answers is hard to follow as a list. The graph shows where each answer
leads.

## Dialogues

Open **Definitions**, **Dialogues**, pick one, and choose **Graph** at the top right. Each box is a
line the NPC says. Each row in a box is a choice of the player, and its link goes to the next line.
A choice marked **[ends]** closes the conversation.

| To | Do this |
|---|---|
| Change where a choice leads | Drag from the choice onto another line. Or click the choice, then click the line |
| End the conversation there | Click the choice, then **End conversation** |
| Add a line and lead to it | Drag from the choice onto empty space. Or click the choice, then **A new line** |
| Add a line or a choice | **Add line**, or **+ Add choice** in a box |
| Change words, conditions and effects, or remove | Click the box. Its full form opens beside the graph |
| Scroll | Drag the background, or use the wheel or two fingers |
| Zoom | Ctrl or Cmd with the wheel, pinch, or **-** and **+**. **Fit** shows everything |
| Arrange | Drag a box, or move the selected one with Ctrl or Cmd and the arrows. **Tidy up** arranges all again |

The list and the graph edit the same dialogue, so undo, the checks and saving work as always.

A box with a dashed outline that says **never reached** is a line no conversation can say: no choice
leads to it, and a conversation never starts there. A conversation starts at the first line whose
conditions hold, so lines after one without conditions are reached only through choices.

Where you put the boxes is kept in `editor/graphs/` of the game folder, so your team sees the same
picture. It is not part of the game you publish. Moving a box is not an edit: undo does not move it
back.

## Events

In **Definitions**, **Events**, choose **Graph** above the commands of a page. Each box is a command,
with a way out for **then** and **else**, for each answer, and for a repeat. Click a box to select
that command and change it with the fields below. Links are changed in the list, not in the graph.
