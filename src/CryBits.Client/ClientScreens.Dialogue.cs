using CryBits.Client.Events;
using CryBits.Client.Interface;
using CryBits.Client.Session;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;

namespace CryBits.Client;

/// <summary>One offered answer of the open dialogue node.</summary>
/// <param name="Choice">The index of the choice in the node definition.</param>
/// <param name="Text">The localized words of the answer.</param>
public sealed record DialogueChoiceOption(int Choice, string Text);

/// <summary>The dialogue panel: what the NPC says and the answers the player can give.</summary>
public sealed partial class ClientScreens
{
    private readonly List<DialogueChoiceOption> _dialogueChoices = [];
    private bool _dialogueOpen;
    private bool _dialogueWaiting;
    private bool _dialogueSingleLine;
    private int _dialogueNode;
    private int _dialogueSelected = -1;
    private string _dialogueSpeakerName = string.Empty;
    private string _dialogueText = string.Empty;

    /// <summary>Whether a conversation or a single NPC line is on screen.</summary>
    public bool DialogueOpen => _dialogueOpen;

    /// <summary>Whether the last answer was sent and the server has not answered yet.</summary>
    public bool DialogueWaiting => _dialogueWaiting;

    /// <summary>Whether the open dialogue is the single line of an NPC without a conversation.</summary>
    public bool DialogueSingleLine => _dialogueSingleLine;

    /// <summary>The localized name of the NPC that speaks, or empty when no dialogue is open.</summary>
    public string DialogueSpeaker => _dialogueSpeakerName;

    /// <summary>The localized text of the open node, or empty when no dialogue is open.</summary>
    public string DialogueText => _dialogueText;

    /// <summary>The choices the open node offers, in definition order.</summary>
    public IReadOnlyList<DialogueChoiceOption> DialogueChoices => _dialogueChoices;

    /// <summary>The position of the selected offered choice, or -1 when there are none.</summary>
    public int SelectedDialogueChoice => _dialogueSelected;

    /// <summary>Moves the selected choice by a number of offered choices, wrapping at the ends.</summary>
    /// <param name="delta">How many choices to move; positive moves down.</param>
    public void MoveDialogueSelection(int delta)
    {
        if (_dialogueChoices.Count == 0)
        {
            _dialogueSelected = -1;
            return;
        }

        int current = _dialogueSelected < 0 ? 0 : _dialogueSelected;
        int next = ((current + delta) % _dialogueChoices.Count + _dialogueChoices.Count) % _dialogueChoices.Count;
        _dialogueSelected = next;
    }

    /// <summary>Selects one offered choice by its position.</summary>
    /// <param name="position">The zero-based position in <see cref="DialogueChoices"/>.</param>
    public void SelectDialogueChoice(int position)
    {
        if (_dialogueChoices.Count == 0)
        {
            _dialogueSelected = -1;
            return;
        }

        if (position < 0 || position >= _dialogueChoices.Count)
        {
            return;
        }

        _dialogueSelected = position;
    }

    /// <summary>Sends the answer of an offered choice, identified by its definition index.</summary>
    /// <param name="choice">The choice index in the open node.</param>
    public void ChooseDialogue(int choice)
    {
        if (!_dialogueOpen || _dialogueWaiting || _dialogueSingleLine)
        {
            return;
        }

        for (var index = 0; index < _dialogueChoices.Count; index++)
        {
            if (_dialogueChoices[index].Choice == choice)
            {
                _dialogueSelected = index;
                SendDialogueChoice(_dialogueNode, choice);
                return;
            }
        }
    }

    /// <summary>Sends the answer at one position of the offered choices.</summary>
    /// <param name="position">The zero-based position in <see cref="DialogueChoices"/>.</param>
    public void ChooseDialogueOrdinal(int position)
    {
        if (position < 0 || position >= _dialogueChoices.Count)
        {
            return;
        }

        _dialogueSelected = position;
        ChooseDialogue(_dialogueChoices[position].Choice);
    }

    /// <summary>Confirms the dialogue: answers the selected choice, or closes when nothing can be chosen.</summary>
    public void ConfirmDialogue()
    {
        if (!_dialogueOpen || _dialogueWaiting)
        {
            return;
        }

        if (_dialogueSingleLine)
        {
            CloseDialogue();
            return;
        }

        if (_dialogueChoices.Count == 0)
        {
            LeaveDialogue();
            return;
        }

        int position = _dialogueSelected >= 0 && _dialogueSelected < _dialogueChoices.Count ? _dialogueSelected : 0;
        _dialogueSelected = position;
        ChooseDialogue(_dialogueChoices[position].Choice);
    }

    /// <summary>Cancels the dialogue: closes a single line or leaves the conversation.</summary>
    public void CancelDialogue()
    {
        if (!_dialogueOpen || _dialogueWaiting)
        {
            return;
        }

        if (_dialogueSingleLine)
        {
            CloseDialogue();
            return;
        }

        LeaveDialogue();
    }

    /// <summary>Leaves the open conversation, or closes a single line without a server request.</summary>
    public void LeaveDialogue()
    {
        if (!_dialogueOpen || _dialogueWaiting)
        {
            return;
        }

        if (_dialogueSingleLine)
        {
            CloseDialogue();
            return;
        }

        SendDialogueChoice(_dialogueNode, DialogueChooseCommand.Leave);
    }

    private void ShowDialogue(in ClientEvent raised)
    {
        ContentSnapshot content = Content;
        string speakerName = content.Definitions.Npcs.TryGet(raised.SpeakerId, out NpcDefinition? npc)
            ? Text(npc.Name)
            : Local("ui.common.someone", "Someone");

        if (raised.DialogueId.IsEmpty)
        {
            if (!content.Definitions.Npcs.TryGet(raised.SpeakerId, out NpcDefinition? lineNpc)
                || lineNpc.Dialogue is not { IsEmpty: false } line)
            {
                return;
            }

            _dialogueSingleLine = true;
            _dialogueNode = 0;
            _dialogueSpeakerName = speakerName;
            _dialogueText = Text(line);
            _dialogueChoices.Clear();
            _dialogueSelected = -1;
            _dialogueWaiting = false;
            _dialogueOpen = true;
            return;
        }

        if (!content.Definitions.Get<DialogueDefinition>().TryGet(raised.DialogueId, out DialogueDefinition? dialogue))
        {
            return;
        }

        int nodeIndex = raised.Amount;
        if ((uint)nodeIndex >= (uint)dialogue.Nodes.Length)
        {
            return;
        }

        DialogueNode node = dialogue.Nodes[nodeIndex];
        _dialogueSingleLine = false;
        _dialogueNode = nodeIndex;
        _dialogueSpeakerName = speakerName;
        _dialogueText = Text(node.Text);
        _dialogueChoices.Clear();
        int mask = raised.Detail;
        for (var index = 0; index < node.Choices.Length && index < 31; index++)
        {
            if ((mask & (1 << index)) != 0)
            {
                _dialogueChoices.Add(new DialogueChoiceOption(index, Text(node.Choices[index].Text)));
            }
        }

        _dialogueSelected = _dialogueChoices.Count > 0 ? 0 : -1;
        _dialogueWaiting = false;
        _dialogueOpen = true;
    }

    private void CloseDialogue()
    {
        _dialogueOpen = false;
        _dialogueWaiting = false;
        _dialogueSingleLine = false;
        _dialogueNode = 0;
        _dialogueSelected = -1;
        _dialogueSpeakerName = string.Empty;
        _dialogueText = string.Empty;
        _dialogueChoices.Clear();
    }

    private void SendDialogueChoice(int node, int choice)
    {
        if (_dialogueWaiting)
        {
            return;
        }

        _dialogueWaiting = true;
        _ = OnGameThread(() => CompleteDialogueChoiceAsync(node, choice));
    }

    private async Task CompleteDialogueChoiceAsync(int node, int choice)
    {
        ClientCommandResult result;
        try
        {
            result = await _session.ChooseDialogueAsync(node, choice);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            result = ClientCommandResult.Fail(exception.Message);
        }

        if (!result.Succeeded)
        {
            _dialogueWaiting = false;
            Log(result.Error!);
        }
    }

    private void BindDialogue(InterfaceBindings b)
    {
        b.Flags["dialogue.visible"] = () => _dialogueOpen;
        b.Flags["dialogue.waiting"] = () => _dialogueWaiting;
        b.Values["dialogue.speaker"] = () => _dialogueSpeakerName;
        b.Values["dialogue.text"] = () => _dialogueText;
        b.Values["dialogue.status"] = DialogueStatus;
        b.Lists["dialogue.choices"] = DialogueChoiceRows;
        b.Actions["rpg.dialogue_leave"] = CancelDialogue;
    }

    private string DialogueStatus() =>
        _dialogueWaiting ? Local("ui.common.waiting", "Waiting for the server...")
        : _dialogueSingleLine
            ? Local("ui.dialogue.continue", "Press Enter, E or Escape to continue.")
            : _dialogueChoices.Count == 0
                ? Local("ui.dialogue.close", "Press Enter or Escape to close.")
                : Local(
                    "ui.dialogue.choose",
                    "Choose with the mouse, arrows and Enter, 1-8, or Escape to leave.");

    private IReadOnlyList<ListEntry> DialogueChoiceRows()
    {
        var rows = new List<ListEntry>(_dialogueChoices.Count);
        for (var index = 0; index < _dialogueChoices.Count; index++)
        {
            var position = index;
            string marker = index == _dialogueSelected ? "> " : "  ";
            rows.Add(new ListEntry(
                $"{marker}{index + 1}. {_dialogueChoices[index].Text}",
                () => ChooseDialogueOrdinal(position)));
        }

        return rows;
    }
}
