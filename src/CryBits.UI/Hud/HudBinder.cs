using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.UI.Theme;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace CryBits.UI.Hud;

/// <summary>
/// Turns a <see cref="HudViewState"/> into a <see cref="HudFrame"/> for one viewport.
/// </summary>
/// <remarks>
/// <para>
/// The binder is the typed seam between the client runtime's view state and a toolkit control. It resolves
/// every element's value by <see cref="HudElement.Binding"/>, applies the element's visibility condition,
/// and resolves text styles from the theme. It never touches a control, a dispatcher, or a client runtime
/// type, so the same binding runs in a headless test and in the desktop shell.
/// </para>
/// <para>
/// <b>Missing element is a startup error.</b> The constructor resolves every id in
/// <see cref="RequiredElementIds"/> through <see cref="HudRuntime.GetElement"/> and throws
/// <see cref="HudElementMissingException"/> when one is absent. A screen that depends on the health bar
/// therefore fails to construct against a document revision that renamed it, instead of showing a HUD with
/// a silent hole in it.
/// </para>
/// <para>
/// Text style tokens and the document's content references are validated by
/// <see cref="HudValidator.Validate(HudDocument, HudValidationContext)"/> before the binder is built. A
/// binder constructed against a theme that lacks a style token throws
/// <see cref="KeyNotFoundException"/>, which is a programmer error, not a player-visible state.
/// </para>
/// <para>
/// <b>Deferred rendering scope.</b> The binder resolves text content, style sizes, and the font and image
/// asset identities, but it does not rasterize glyphs from the content font atlas or decode UI-atlas images.
/// That presentation step is W8-H work: the frame carries the resolved
/// <see cref="HudElementFrame.Font"/> and <see cref="HudElementFrame.Image"/> identities, so a host can
/// replace the text and image factories without touching the document or the binding.
/// </para>
/// </remarks>
public sealed class HudBinder
{
    private readonly HudRuntime _runtime;
    private readonly UiTheme _theme;
    private readonly Func<LocalizationKey, string> _resolveText;
    private readonly Dictionary<HudElementId, UiTextStyle> _styles;
    private readonly ImmutableArray<HudElementId> _required;

    /// <summary>Creates a binder over one runtime and theme.</summary>
    /// <param name="runtime">The runtime that resolves the document.</param>
    /// <param name="theme">The theme the element style tokens resolve against.</param>
    /// <param name="requiredElementIds">
    /// The element ids the screen needs, or <see langword="null"/> for
    /// <see cref="HudElementIds.RequiredForGameScreen"/>.
    /// </param>
    /// <param name="resolveText">
    /// The localization resolver, or <see langword="null"/> to render the key text itself. The fallback
    /// keeps a missing locale visible in QA instead of hiding the element.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="runtime"/> or <paramref name="theme"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HudElementMissingException">A required element is absent from the document.</exception>
    public HudBinder(
        HudRuntime runtime,
        UiTheme theme,
        IReadOnlyList<HudElementId>? requiredElementIds = null,
        Func<LocalizationKey, string>? resolveText = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(theme);

        _runtime = runtime;
        _theme = theme;
        _resolveText = resolveText ?? (static key => key.Value);
        _required = requiredElementIds is null
            ? HudElementIds.RequiredForGameScreen
            : [.. requiredElementIds];

        foreach (HudElementId id in _required)
        {
            _runtime.GetElement(id);
        }

        _styles = new Dictionary<HudElementId, UiTextStyle>();
        foreach (HudElement element in runtime.Elements)
        {
            if (!string.IsNullOrWhiteSpace(element.TextStyleToken))
            {
                _styles[element.Id] = theme.GetTextStyle(element.TextStyleToken);
            }
        }
    }

    /// <summary>The runtime the binder resolves against.</summary>
    public HudRuntime Runtime => _runtime;

    /// <summary>The theme the binder resolves styles against.</summary>
    public UiTheme Theme => _theme;

    /// <summary>The element ids the screen requires; each was resolved at construction.</summary>
    public ImmutableArray<HudElementId> RequiredElementIds => _required;

    /// <summary>Binds one view state for one viewport.</summary>
    /// <param name="viewport">The viewport to lay the document out for.</param>
    /// <param name="state">The view state to bind.</param>
    /// <returns>The resolved frame.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public HudFrame Bind(HudViewport viewport, HudViewState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        HudLayout layout = _runtime.Layout(viewport);
        if (layout.Elements.IsDefaultOrEmpty)
        {
            return HudFrame.Empty;
        }

        var frames = new HudElementFrame[layout.Elements.Length];
        var index = 0;
        foreach (HudLayoutElement laidOut in layout.Elements)
        {
            frames[index++] = BindElement(laidOut, state);
        }

        return new HudFrame(viewport, layout.ContentBounds, [.. frames]);
    }

    private HudElementFrame BindElement(HudLayoutElement laidOut, HudViewState state)
    {
        HudElement element = laidOut.Element;
        bool visible = IsVisible(element.Visibility, state);
        (string text, int fill) = ResolveValue(element, state);

        AssetId font = element.Font;
        if (_styles.TryGetValue(element.Id, out UiTextStyle? style))
        {
            font = UiTheme.ResolveFont(element.Font, style);
        }

        return new HudElementFrame(
            element.Id,
            element.Kind,
            laidOut.Bounds,
            element.ZOrder,
            visible,
            text,
            fill,
            element.Image,
            font,
            element.TextStyleToken,
            element.IsFocusable);
    }

    private (string Text, int Fill) ResolveValue(HudElement element, HudViewState state)
    {
        switch (element.Binding)
        {
            case HudBindingKind.PlayerName:
                return (state.PlayerName, 0);

            case HudBindingKind.PlayerLevel:
                return (state.Level.ToString(CultureInfo.InvariantCulture), 0);

            case HudBindingKind.Health:
                return (
                    FormatPool(state.Vitals.Hp, state.Vitals.MaxHp),
                    state.Vitals.HealthPermille);

            case HudBindingKind.Mana:
                return (
                    FormatPool(state.Vitals.Mp, state.Vitals.MaxMp),
                    state.Vitals.ManaPermille);

            case HudBindingKind.Experience:
                return (
                    FormattableString.Invariant($"{state.ExperiencePermille / 10}%"),
                    Math.Clamp(state.ExperiencePermille, 0, 1000));

            case HudBindingKind.Hotbar:
                return (FormatHotbar(element.HotbarSlot, state.SafeHotbar), 0);

            case HudBindingKind.ChatLog:
                return (FormatChat(state.SafeChat), 0);

            case HudBindingKind.TargetName:
                return (state.TargetName, 0);

            case HudBindingKind.None:
            default:
                return (_resolveText(element.TextKey), 0);
        }
    }

    /// <summary>Evaluates an element's typed visibility condition.</summary>
    /// <param name="visibility">The condition.</param>
    /// <param name="state">The state to evaluate against.</param>
    /// <returns>Whether the element is visible.</returns>
    public static bool IsVisible(HudVisibility visibility, HudViewState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        return visibility switch
        {
            HudVisibility.Always => true,
            HudVisibility.WhileAlive => state.IsAlive,
            HudVisibility.WhileDead => !state.IsAlive,
            HudVisibility.WhileHasTarget => !string.IsNullOrEmpty(state.TargetName),
            HudVisibility.WhileChatUnread => state.UnreadChatCount > 0,
            _ => false,
        };
    }

    private static string FormatPool(int current, int maximum) =>
        FormattableString.Invariant($"{current}/{maximum}");

    private static string FormatHotbar(int slot, ImmutableArray<HudHotbarSlot> hotbar)
    {
        if (slot >= 0)
        {
            foreach (HudHotbarSlot candidate in hotbar)
            {
                if (candidate.Slot == slot)
                {
                    return FormatSlot(candidate);
                }
            }

            return string.Empty;
        }

        if (hotbar.IsDefaultOrEmpty)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        for (var index = 0; index < hotbar.Length; index++)
        {
            if (index > 0)
            {
                builder.Append("  ");
            }

            builder.Append(FormatSlot(hotbar[index]));
        }

        return builder.ToString();
    }

    private static string FormatSlot(HudHotbarSlot slot)
    {
        string label = slot.IsEmpty
            ? FormattableString.Invariant($"[{slot.Slot + 1}]")
            : FormattableString.Invariant($"[{slot.Slot + 1}] {slot.Label}");

        return slot.Amount > 1
            ? FormattableString.Invariant($"{label} x{slot.Amount}")
            : label;
    }

    private static string FormatChat(ImmutableArray<HudChatLine> chat)
    {
        if (chat.IsDefaultOrEmpty)
        {
            return string.Empty;
        }

        int first = Math.Max(0, chat.Length - HudLimits.VisibleChatLines);
        var builder = new StringBuilder();
        for (var index = first; index < chat.Length; index++)
        {
            HudChatLine line = chat[index];
            if (index > first)
            {
                builder.Append('\n');
            }

            if (line.Channel != HudChatChannel.System && !string.IsNullOrEmpty(line.Sender))
            {
                builder.Append(line.Sender).Append(": ");
            }

            builder.Append(line.Message);
        }

        return builder.ToString();
    }
}
