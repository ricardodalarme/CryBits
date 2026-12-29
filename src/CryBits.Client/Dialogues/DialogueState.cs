using System.Collections.Immutable;
using CryBits.Client.Chat;
using CryBits.Client.Commands;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Events;
using CryBits.Rendering.Views;

namespace CryBits.Client.Dialogues;

/// <summary>One offered answer of the open dialogue node.</summary>
/// <param name="Choice">The index of the choice in the node definition.</param>
/// <param name="Text">The localized words of the answer.</param>
/// <param name="Locked">Whether it is shown but cannot be picked.</param>
public sealed record DialogueChoiceOption(int Choice, string Text, bool Locked = false);

/// <summary>The conversation on screen: what the NPC or map event says and the answers the player can give.</summary>
public sealed class DialogueState(ScreenContext context) : ScreenPart(context)
{
    private readonly List<DialogueChoiceOption> _dialogueChoices = [];
    private ImmutableArray<string> _codes = [];
    private EventViewsView _event = EventViewsView.Empty;
    private int _dialogueNode;

    /// <summary>Whether a conversation or a single NPC line is on screen.</summary>
    public bool IsOpen
    {
        get;
        private set
        {
            if (field != value)
            {
                field = value;
                Context.Changed();
            }
        }
    }

    /// <summary>The line that says how to answer.</summary>
    public string Hint => DialogueStatus();

    /// <summary>Whether the last answer was sent and the server has not answered yet.</summary>
    public bool Waiting { get; private set; }

    /// <summary>Whether what is on screen comes from a map event.</summary>
    public bool ShowsEvent { get; private set; }

    /// <summary>Whether the open dialogue is the single line of an NPC without a conversation.</summary>
    public bool SingleLine { get; private set; }

    /// <summary>The localized name of the NPC that speaks, or empty when no dialogue is open.</summary>
    public string Speaker { get; private set; } = string.Empty;

    /// <summary>The localized text of the open node, or empty when no dialogue is open.</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>The choices the open node offers, in definition order.</summary>
    public IReadOnlyList<DialogueChoiceOption> Choices => _dialogueChoices;

    /// <summary>The position of the selected offered choice, or -1 when there are none.</summary>
    public int Selected { get; private set; } = -1;

    /// <summary>Moves the selected choice by a number of offered choices, wrapping at the ends.</summary>
    /// <param name="delta">How many choices to move; positive moves down.</param>
    public void MoveSelection(int delta)
    {
        if (_dialogueChoices.Count == 0)
        {
            Selected = -1;
            return;
        }

        var current = Selected < 0 ? 0 : Selected;
        var next = ((current + delta) % _dialogueChoices.Count + _dialogueChoices.Count) % _dialogueChoices.Count;
        Selected = next;
    }

    /// <summary>Selects one offered choice by its position.</summary>
    /// <param name="position">The zero-based position in <see cref="Choices"/>.</param>
    public void Select(int position)
    {
        if (_dialogueChoices.Count == 0)
        {
            Selected = -1;
            return;
        }

        if (position < 0 || position >= _dialogueChoices.Count)
        {
            return;
        }

        Selected = position;
    }

    /// <summary>Sends the answer of an offered choice, identified by its definition index.</summary>
    /// <param name="choice">The choice index in the open node.</param>
    public void Choose(int choice)
    {
        if (!IsOpen || Waiting || SingleLine)
        {
            return;
        }

        for (var index = 0; index < _dialogueChoices.Count; index++)
        {
            if (_dialogueChoices[index].Choice == choice && !_dialogueChoices[index].Locked)
            {
                Selected = index;
                if (ShowsEvent)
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
    /// <param name="position">The zero-based position in <see cref="Choices"/>.</param>
    public void ChooseOrdinal(int position)
    {
        if (position < 0 || position >= _dialogueChoices.Count)
        {
            return;
        }

        Selected = position;
        Choose(_dialogueChoices[position].Choice);
    }

    /// <summary>Confirms the dialogue: answers the selected choice, or closes when nothing can be chosen.</summary>
    public void Confirm()
    {
        if (!IsOpen || Waiting)
        {
            return;
        }

        if (ShowsEvent && _dialogueChoices.Count == 0)
        {
            SendEventAnswer(AnswerEvent.Continue);
            return;
        }

        if (SingleLine)
        {
            Close();
            return;
        }

        // Locked answers are only read: with nothing else offered, confirming leaves.
        if (_dialogueChoices.TrueForAll(static choice => choice.Locked))
        {
            Leave();
            return;
        }

        var position = Selected >= 0 && Selected < _dialogueChoices.Count ? Selected : 0;
        Selected = position;
        Choose(_dialogueChoices[position].Choice);
    }

    /// <summary>Cancels the dialogue: closes a single line or leaves the conversation.</summary>
    public void Cancel()
    {
        if (!IsOpen || Waiting)
        {
            return;
        }

        if (ShowsEvent)
        {
            // An event is left by answering it: a question has to be answered.
            if (_dialogueChoices.Count == 0)
            {
                SendEventAnswer(AnswerEvent.Continue);
            }

            return;
        }

        if (SingleLine)
        {
            Close();
            return;
        }

        Leave();
    }

    /// <summary>Leaves the open conversation, or closes a single line without a server request.</summary>
    public void Leave()
    {
        if (!IsOpen || Waiting || ShowsEvent)
        {
            return;
        }

        if (SingleLine)
        {
            Close();
            return;
        }

        SendDialogueChoice(_dialogueNode, ChooseDialogue.Leave);
    }

    private void Show(in DialogueShownRaised raised)
    {
        var content = Context.Content;
        var speakerName = content.Definitions.Npcs.TryGet(raised.SpeakerId, out var npc)
            ? Context.Texts.Text(npc.Name)
            : Context.Texts.Local("ui.common.someone", "Someone");

        if (raised.DialogueId.IsEmpty)
        {
            if (
                !content.Definitions.Npcs.TryGet(raised.SpeakerId, out var lineNpc)
                || lineNpc.Dialogue is not { IsEmpty: false } line
            )
            {
                return;
            }

            SingleLine = true;
            _codes = [];
            _dialogueNode = 0;
            Speaker = speakerName;
            Text = Line(line);
            _dialogueChoices.Clear();
            Selected = -1;
            Waiting = false;
            IsOpen = true;
            return;
        }

        if (!content.Definitions.Get<DialogueDefinition>().TryGet(raised.DialogueId, out var dialogue))
        {
            return;
        }

        var nodeIndex = raised.Node;
        if ((uint)nodeIndex >= (uint)dialogue.Nodes.Length)
        {
            return;
        }

        var node = dialogue.Nodes[nodeIndex];
        _codes = TextCodes.Of(content.Localization, TextCodes.Keys(node));
        SingleLine = false;
        _dialogueNode = nodeIndex;
        Speaker = speakerName;
        Text = Line(node.Text);
        _dialogueChoices.Clear();
        var mask = raised.Choices;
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
                    new DialogueChoiceOption(index, $"{Line(choice.Text)} ({Line(choice.LockedText)})", Locked: true)
                );
            }
        }

        Selected =
            _dialogueChoices.Count > 0 ? Math.Max(0, _dialogueChoices.FindIndex(static option => !option.Locked)) : -1;
        Waiting = false;
        IsOpen = true;
    }

    /// <inheritdoc />
    public override void Update()
    {
        var seen = Context.Self?.Events ?? EventViewsView.Empty;
        if (
            seen.Prompt == _event.Prompt
            && seen.PromptPage == _event.PromptPage
            && seen.PromptStep == _event.PromptStep
            && seen.PromptChoices == _event.PromptChoices
        )
        {
            return;
        }

        _event = seen;
        if (seen.Asks)
        {
            ShowEvent(seen);
        }
        else if (ShowsEvent)
        {
            Close();
        }
    }

    // Writers put {name} where the player's name belongs, and other codes whose values the server sends.
    private string Line(LocalizationKey key) => Line(key, _codes, Context.Self?.TextValues ?? []);

    private string Line(LocalizationKey key, ImmutableArray<string> codes, ImmutableArray<string> values) =>
        TextCodes
            .Fill(Context.Texts.Text(key), codes, values.IsDefault ? [] : values)
            .Replace("{name}", Context.Player.Name, StringComparison.Ordinal);

    private void ShowEvent(EventViewsView seen)
    {
        var content = Context.Content;
        if (
            !content.Definitions.Events.TryGet(seen.Prompt, out var definition)
            || seen.PromptPage >= definition.Pages.Length
        )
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
                Text = Line(say.Text);
                break;
            case ChoicesCommand question:
                Text = Line(question.Text);
                for (var index = 0; index < question.Choices.Length; index++)
                {
                    if ((seen.PromptChoices & (1 << index)) != 0)
                    {
                        _dialogueChoices.Add(new DialogueChoiceOption(index, Line(question.Choices[index].Text)));
                    }
                }

                break;
            default:
                // The player is only held, as during a scene: nothing to show.
                if (ShowsEvent)
                {
                    Close();
                }

                return;
        }

        ShowsEvent = true;
        SingleLine = false;
        Speaker = Context.Texts.Text(definition.Name);
        Selected =
            _dialogueChoices.Count > 0 ? Math.Max(0, _dialogueChoices.FindIndex(static option => !option.Locked)) : -1;
        Waiting = false;
        IsOpen = true;
    }

    private void SendEventAnswer(int choice)
    {
        if (Waiting)
        {
            return;
        }

        Waiting = true;
        var step = _event.PromptStep;
        _ = Context.Requests.Run(() =>
            CompleteAsync(() => new DialogueSender(Context.Session.Commands).AnswerEventAsync(step, choice))
        );
    }

    /// <summary>Takes the conversation off screen without asking the server.</summary>
    public void Close()
    {
        ShowsEvent = false;
        IsOpen = false;
        Waiting = false;
        SingleLine = false;
        _dialogueNode = 0;
        Selected = -1;
        Speaker = string.Empty;
        Text = string.Empty;
        _dialogueChoices.Clear();
    }

    private void SendDialogueChoice(int node, int choice)
    {
        if (Waiting)
        {
            return;
        }

        Waiting = true;
        _ = Context.Requests.Run(() =>
            CompleteAsync(() => new DialogueSender(Context.Session.Commands).ChooseDialogueAsync(node, choice))
        );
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
            Waiting = false;
            Context.State<ChatLog>().Add(result.Error!);
        }
    }

    internal void Read(DialogueShownRaised shown)
    {
        if (shown.Subject == Context.Player.Key)
        {
            Show(shown);
        }
    }

    internal void Read(EventCueRaised cue)
    {
        if (cue.Subject != Context.Player.Key)
        {
            return;
        }

        if (cue.Page == EventCueEvent.CommandListed)
        {
            ListCommand(cue);
            return;
        }

        if (cue.CueCommand(Context.Content) is NoticeCommand notice)
        {
            var codes = TextCodes.Of(Context.Content.Localization, TextCodes.Keys(notice));
            Context.State<ChatLog>().Add(Line(notice.Text, codes, cue.TextValues));
        }
    }

    internal void Read(DialogueClosedRaised closed)
    {
        if (closed.Subject == Context.Player.Key)
        {
            Close();
        }
    }

    internal void ResetFromReplica() => Close();

    // One line of /help: the command, the values it takes and what the maker says about it.
    private void ListCommand(in EventCueRaised raised)
    {
        if (
            Context.Content.Definitions.Events.TryGet(
                new ContentId<EventDefinition>(raised.EventId),
                out var definition
            )
            && (uint)raised.Page < (uint)definition.Pages.Length
        )
        {
            var page = definition.Pages[raised.Page];
            var values = string.Concat(page.Values.Select(static value => $" <{value}>"));
            Context.State<ChatLog>().Add($"/{page.About}{values} - {Context.Texts.Text(page.Help)}");
        }
    }

    /// <inheritdoc />
    public override bool OnRefused(string reason)
    {
        // The refused request may have been the answer; the conversation stays and can be answered again.
        Waiting = false;
        return false;
    }

    private string DialogueStatus() =>
        Waiting ? Context.Texts.Local("ui.common.waiting", "Waiting for the server...")
        : ShowsEvent
            ? _dialogueChoices.Count == 0
                    ? Context.Texts.Local("ui.dialogue.continue", "Press Enter, E or Escape to continue.")
                : Context.Texts.Local("ui.dialogue.answer", "Choose with the mouse, arrows and Enter, or 1-8.")
        : SingleLine ? Context.Texts.Local("ui.dialogue.continue", "Press Enter, E or Escape to continue.")
        : _dialogueChoices.Count == 0 ? Context.Texts.Local("ui.dialogue.close", "Press Enter or Escape to close.")
        : Context.Texts.Local(
            "ui.dialogue.choose",
            "Choose with the mouse, arrows and Enter, 1-8, or Escape to leave."
        );
}
