using CryBits.Client.Screens;
using CryBits.Gameplay.Shared.Dialogues;
using System.Collections.Immutable;
using CryBits.Content.Localization;
using CryBits.Client.Events;
using CryBits.Client.Interface;
using CryBits.Client.Session;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Gameplay.Shared.Events;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Dialogues;

/// <summary>One offered answer of the open dialogue node.</summary>
/// <param name="Choice">The index of the choice in the node definition.</param>
/// <param name="Text">The localized words of the answer.</param>
/// <param name="Locked">Whether it is shown but cannot be picked.</param>
public sealed record DialogueChoiceOption(int Choice, string Text, bool Locked = false);

/// <summary>The dialogue panel: what the NPC says and the answers the player can give.</summary>
public sealed class DialogueWindow(ScreenContext context) : ClientWindow(context)
{
    private readonly List<DialogueChoiceOption> _dialogueChoices = [];
    private ImmutableArray<string> _codes = [];
    private bool _dialogueWaiting;
    private bool _dialogueSingleLine;
    private EventViewsView _event = EventViewsView.Empty;
    private bool _eventOpen;
    private int _dialogueNode;
    private int _dialogueSelected = -1;
    private string _dialogueSpeakerName = string.Empty;
    private string _dialogueText = string.Empty;

    /// <summary>Whether a conversation or a single NPC line is on screen. Setting it false ends it here.</summary>
    public override bool IsOpen
    {
        get => base.IsOpen;
        set
        {
            if (value)
            {
                base.IsOpen = true;
            }
            else
            {
                CloseDialogue();
            }
        }
    }

    /// <summary>Whether the last answer was sent and the server has not answered yet.</summary>
    public bool DialogueWaiting => _dialogueWaiting;

    /// <summary>Whether what is on screen comes from a map event.</summary>
    public bool ShowsEvent => _eventOpen;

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
        if (!IsOpen || _dialogueWaiting || _dialogueSingleLine)
        {
            return;
        }

        for (var index = 0; index < _dialogueChoices.Count; index++)
        {
            if (_dialogueChoices[index].Choice == choice && !_dialogueChoices[index].Locked)
            {
                _dialogueSelected = index;
                if (_eventOpen)
                {
                    SendEventAnswer(choice);
                }
                else
                {
                    SendDialogueChoice(_dialogueNode, choice);
                }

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
        if (!IsOpen || _dialogueWaiting)
        {
            return;
        }

        if (_eventOpen && _dialogueChoices.Count == 0)
        {
            SendEventAnswer(EventAnswerCommand.Continue);
            return;
        }

        if (_dialogueSingleLine)
        {
            CloseDialogue();
            return;
        }

        // Locked answers are only read: with nothing else offered, confirming leaves.
        if (_dialogueChoices.TrueForAll(static choice => choice.Locked))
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
        if (!IsOpen || _dialogueWaiting)
        {
            return;
        }

        if (_eventOpen)
        {
            // An event is left by answering it: a question has to be answered.
            if (_dialogueChoices.Count == 0)
            {
                SendEventAnswer(EventAnswerCommand.Continue);
            }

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
        if (!IsOpen || _dialogueWaiting || _eventOpen)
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
        ContentSnapshot content = Context.Content;
        string speakerName = content.Definitions.Npcs.TryGet(raised.SpeakerId, out NpcDefinition? npc)
            ? Context.Texts.Text(npc.Name)
            : Context.Texts.Local("ui.common.someone", "Someone");

        if (raised.DialogueId.IsEmpty)
        {
            if (!content.Definitions.Npcs.TryGet(raised.SpeakerId, out NpcDefinition? lineNpc)
                || lineNpc.Dialogue is not { IsEmpty: false } line)
            {
                return;
            }

            _dialogueSingleLine = true;
            _codes = [];
            _dialogueNode = 0;
            _dialogueSpeakerName = speakerName;
            _dialogueText = Line(line);
            _dialogueChoices.Clear();
            _dialogueSelected = -1;
            _dialogueWaiting = false;
            base.IsOpen = true;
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
        _codes = TextCodes.Of(content.Localization, TextCodes.Keys(node));
        _dialogueSingleLine = false;
        _dialogueNode = nodeIndex;
        _dialogueSpeakerName = speakerName;
        _dialogueText = Line(node.Text);
        _dialogueChoices.Clear();
        int mask = raised.Detail;
        for (var index = 0; index < node.Choices.Length && index < 31; index++)
        {
            var choice = node.Choices[index];
            if ((mask & (1 << index)) != 0)
            {
                _dialogueChoices.Add(new DialogueChoiceOption(index, Line(choice.Text)));
            }
            else if (!choice.LockedText.IsEmpty)
            {
                _dialogueChoices.Add(
                    new DialogueChoiceOption(index, $"{Line(choice.Text)} ({Line(choice.LockedText)})", Locked: true));
            }
        }

        _dialogueSelected = _dialogueChoices.Count > 0
            ? Math.Max(0, _dialogueChoices.FindIndex(static option => !option.Locked))
            : -1;
        _dialogueWaiting = false;
        base.IsOpen = true;
    }

    /// <inheritdoc />
    public override void Update()
    {
        var seen = Context.Self?.Events ?? EventViewsView.Empty;
        if (seen.Prompt == _event.Prompt && seen.PromptPage == _event.PromptPage
            && seen.PromptStep == _event.PromptStep && seen.PromptChoices == _event.PromptChoices)
        {
            return;
        }

        _event = seen;
        if (seen.Asks)
        {
            ShowEvent(seen);
        }
        else if (_eventOpen)
        {
            CloseDialogue();
        }
    }

    // Writers put {name} where the player's name belongs, and other codes whose values the server sends.
    private string Line(LocalizationKey key) => Line(key, _codes, Context.Self?.TextValues ?? []);

    private string Line(LocalizationKey key, ImmutableArray<string> codes, ImmutableArray<string> values) =>
        TextCodes.Fill(Context.Texts.Text(key), codes, values.IsDefault ? [] : values)
            .Replace("{name}", Context.Player.Name, StringComparison.Ordinal);

    private void ShowEvent(EventViewsView seen)
    {
        ContentSnapshot content = Context.Content;
        if (!content.Definitions.Events.TryGet(seen.Prompt, out var definition)
            || seen.PromptPage >= definition.Pages.Length)
        {
            return;
        }

        var program = EventProgram.Compile(definition.Pages[seen.PromptPage].Commands, content.Definitions.Events);
        if ((uint)seen.PromptStep >= (uint)program.Length)
        {
            return;
        }

        _dialogueChoices.Clear();
        _codes = TextCodes.Of(content.Localization, TextCodes.Keys(program[seen.PromptStep].Command));
        switch (program[seen.PromptStep].Command)
        {
            case SayCommand say:
                _dialogueText = Line(say.Text);
                break;
            case ChoicesCommand question:
                _dialogueText = Line(question.Text);
                for (var index = 0; index < question.Choices.Length; index++)
                {
                    if ((seen.PromptChoices & (1 << index)) != 0)
                    {
                        _dialogueChoices.Add(
                            new DialogueChoiceOption(index, Line(question.Choices[index].Text)));
                    }
                }

                break;
            default:
                // The player is only held, as during a scene: nothing to show.
                if (_eventOpen)
                {
                    CloseDialogue();
                }

                return;
        }

        _eventOpen = true;
        _dialogueSingleLine = false;
        _dialogueSpeakerName = Context.Texts.Text(definition.Name);
        _dialogueSelected = _dialogueChoices.Count > 0
            ? Math.Max(0, _dialogueChoices.FindIndex(static option => !option.Locked))
            : -1;
        _dialogueWaiting = false;
        base.IsOpen = true;
    }

    private void SendEventAnswer(int choice)
    {
        if (_dialogueWaiting)
        {
            return;
        }

        _dialogueWaiting = true;
        var step = _event.PromptStep;
        _ = Context.Requests.Run(() => CompleteAsync(() => Context.Session.Commands.AnswerEventAsync(step, choice)));
    }

    private void CloseDialogue()
    {
        _eventOpen = false;
        base.IsOpen = false;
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
        _ = Context.Requests.Run(() => CompleteAsync(() => Context.Session.Commands.ChooseDialogueAsync(node, choice)));
    }

    private async Task CompleteAsync(Func<Task<ClientCommandResult>> send)
    {
        ClientCommandResult result;
        try
        {
            result = await send();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            result = ClientCommandResult.Fail(exception.Message);
        }

        if (!result.Succeeded)
        {
            _dialogueWaiting = false;
            Context.Log.Add(result.Error!);
        }
    }

    /// <inheritdoc />
    public override bool ReadCapturedKeys(ScreenKeys keys)
    {
        if (!IsOpen)
        {
            return false;
        }

        ReadKeys(keys);
        return true;
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        var self = Context.Player.Key;
        switch (raised.Kind)
        {
            case ClientEventKind.DialogueShown when raised.Subject == self:
                ShowDialogue(raised);
                break;
            case ClientEventKind.EventCue when raised.Subject == self && raised.Detail == EventCueEvent.CommandListed:
                ListCommand(raised);
                break;
            case ClientEventKind.EventCue when raised.Subject == self:
                if (raised.CueCommand(Context.Content) is NoticeCommand notice)
                {
                    var codes = TextCodes.Of(Context.Content.Localization, TextCodes.Keys(notice));
                    Context.Log.Add(Line(notice.Text, codes, raised.TextValues));
                }

                break;
            case ClientEventKind.DialogueClosed when raised.Subject == self:
            case ClientEventKind.ReplicaReset:
                CloseDialogue();
                break;
        }
    }

    // One line of /help: the command, the values it takes and what the maker says about it.
    private void ListCommand(in ClientEvent raised)
    {
        if (Guid.TryParse(raised.Message, out var id)
            && Context.Content.Definitions.Events.TryGet(new ContentId<EventDefinition>(id), out var definition)
            && (uint)raised.Amount < (uint)definition.Pages.Length)
        {
            var page = definition.Pages[raised.Amount];
            var values = string.Concat(page.Values.Select(static value => $" <{value}>"));
            Context.Log.Add($"/{page.About}{values} - {Context.Texts.Text(page.Help)}");
        }
    }

    /// <inheritdoc />
    public override bool OnRefused(string reason)
    {
        // The refused request may have been the answer; the conversation stays and can be answered again.
        _dialogueWaiting = false;
        return false;
    }

    private static readonly Keys[] DialogueNumberKeys =
    [
        Keys.D1, Keys.D2, Keys.D3, Keys.D4, Keys.D5, Keys.D6, Keys.D7, Keys.D8,
    ];

    private static readonly Keys[] DialoguePadNumberKeys =
    [
        Keys.NumPad1, Keys.NumPad2, Keys.NumPad3, Keys.NumPad4,
        Keys.NumPad5, Keys.NumPad6, Keys.NumPad7, Keys.NumPad8,
    ];

    private void ReadKeys(ScreenKeys keys)
    {
        if (keys.Pressed(Keys.Up) || keys.Pressed(Keys.W) || keys.PadPressed(Buttons.DPadUp))
        {
            MoveDialogueSelection(-1);
        }

        if (keys.Pressed(Keys.Down) || keys.Pressed(Keys.S) || keys.PadPressed(Buttons.DPadDown))
        {
            MoveDialogueSelection(1);
        }

        for (var index = 0; index < DialogueNumberKeys.Length; index++)
        {
            if (keys.Pressed(DialogueNumberKeys[index]) || keys.Pressed(DialoguePadNumberKeys[index]))
            {
                ChooseDialogueOrdinal(index);
                return;
            }
        }

        if (keys.Pressed(Keys.Enter) || keys.Pressed(Keys.Space) || keys.Pressed(Keys.E) || keys.PadPressed(Buttons.A))
        {
            ConfirmDialogue();
        }
        else if (keys.Pressed(Keys.Escape) || keys.PadPressed(Buttons.B) || keys.PadPressed(Buttons.Back))
        {
            CancelDialogue();
        }
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings b)
    {
        b.Values["hud.dialogue_leave"] = () => Context.Texts.Local("ui.hud.dialogue_leave", "Close");
        b.Flags["dialogue.visible"] = () => IsOpen;
        b.Flags["dialogue.waiting"] = () => _dialogueWaiting;
        b.Values["dialogue.speaker"] = () => _dialogueSpeakerName;
        b.Values["dialogue.text"] = () => _dialogueText;
        b.Values["dialogue.status"] = DialogueStatus;
        b.Lists["dialogue.choices"] = DialogueChoiceRows;
        b.Actions["rpg.dialogue_leave"] = CancelDialogue;
    }

    private string DialogueStatus() =>
        _dialogueWaiting ? Context.Texts.Local("ui.common.waiting", "Waiting for the server...")
        : _eventOpen
            ? _dialogueChoices.Count == 0
                ? Context.Texts.Local("ui.dialogue.continue", "Press Enter, E or Escape to continue.")
                : Context.Texts.Local("ui.dialogue.answer", "Choose with the mouse, arrows and Enter, or 1-8.")
        : _dialogueSingleLine
            ? Context.Texts.Local("ui.dialogue.continue", "Press Enter, E or Escape to continue.")
            : _dialogueChoices.Count == 0
                ? Context.Texts.Local("ui.dialogue.close", "Press Enter or Escape to close.")
                : Context.Texts.Local(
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
