using CryBits.Client.UI.Ports;
using CryBits.Client.UI.Theme;
using CryBits.Presentation.Views;
using System.Collections.ObjectModel;
using System.Globalization;

namespace CryBits.Client.UI.ViewModels.Overlays;

/// <summary>
/// The modal overlays the game screen can show.
/// </summary>
/// <remarks>
/// The values are stable: a screen opens an overlay by kind, and the factory maps the kind to one typed
/// view model. No string key or control type is passed around.
/// </remarks>
public enum OverlayKind : byte
{
    /// <summary>The inventory grid.</summary>
    Inventory = 0,

    /// <summary>A shop's stock.</summary>
    Shop = 1,

    /// <summary>The party roster.</summary>
    Party = 2,

    /// <summary>The trade window.</summary>
    Trade = 3,

    /// <summary>Audio, text scale, and HUD options.</summary>
    Settings = 4,
}

/// <summary>
/// Base class for a modal overlay.
/// </summary>
/// <remarks>
/// An overlay never closes itself and never reaches into the game screen. It raises
/// <see cref="CloseRequested"/>; the game screen owns the modal host, the focus trap, and the focus
/// restoration, so every overlay closes through the same path.
/// </remarks>
public abstract class OverlayViewModel : ViewModelBase
{
    /// <summary>Creates the overlay and its close command.</summary>
    protected OverlayViewModel() =>
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke(this, EventArgs.Empty));

    /// <summary>Raised when the player asks to close the overlay.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>The overlay title.</summary>
    public abstract string Title { get; }

    /// <summary>The close command the title bar binds.</summary>
    public RelayCommand CloseCommand { get; }
}

/// <summary>
/// Creates the overlay view models for the game screen.
/// </summary>
/// <remarks>
/// The factory is explicit so the game screen never resolves a view model from a container and the
/// overlay constructors stay typed.
/// </remarks>
public interface IOverlayViewModelFactory
{
    /// <summary>Creates an overlay.</summary>
    /// <param name="kind">The overlay to create.</param>
    /// <returns>The overlay view model.</returns>
    OverlayViewModel Create(OverlayKind kind);
}

/// <summary>
/// One inventory slot row.
/// </summary>
/// <param name="Slot">The zero-based slot index.</param>
/// <param name="Label">The item label, or empty for an empty slot.</param>
/// <param name="Amount">The stack size.</param>
public sealed record InventorySlotViewModel(int Slot, string Label, int Amount)
{
    /// <summary>Returns whether the slot is empty.</summary>
    public bool IsEmpty => string.IsNullOrEmpty(Label) || Amount <= 0;

    /// <summary>The slot caption.</summary>
    public string SlotLabel => (Slot + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>The display text.</summary>
    public string Display => IsEmpty
        ? string.Empty
        : Amount > 1
            ? FormattableString.Invariant($"{Label} x{Amount}")
            : Label;
}

/// <summary>
/// The inventory overlay.
/// </summary>
public sealed class InventoryOverlayViewModel : OverlayViewModel
{
    /// <summary>Creates the overlay.</summary>
    public InventoryOverlayViewModel()
    {
        Slots.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    /// <inheritdoc />
    public override string Title => "Inventory";

    /// <summary>The occupied slots.</summary>
    public ObservableCollection<InventorySlotViewModel> Slots { get; } = [];

    /// <summary>Returns whether the inventory has no items.</summary>
    public bool IsEmpty => Slots.Count == 0;

    /// <summary>The empty-state message.</summary>
    public string EmptyMessage => UiStrings.InventoryEmpty;

    /// <summary>Replaces the rows from the replicated inventory.</summary>
    /// <param name="inventory">The inventory, or <see langword="null"/> when none is replicated.</param>
    /// <param name="labels">The item-label resolver.</param>
    /// <exception cref="ArgumentNullException"><paramref name="labels"/> is <see langword="null"/>.</exception>
    public void Load(InventoryView? inventory, IItemLabelResolver labels)
    {
        ArgumentNullException.ThrowIfNull(labels);

        Slots.Clear();
        if (inventory is null)
        {
            return;
        }

        for (var index = 0; index < inventory.Slots.Length; index++)
        {
            InventorySlotView slot = inventory[index];
            if (slot.IsEmpty)
            {
                continue;
            }

            Slots.Add(new InventorySlotViewModel(index, labels.Resolve(slot.Item), slot.Amount));
        }
    }
}

/// <summary>
/// One shop offer row.
/// </summary>
/// <param name="Name">The item label.</param>
/// <param name="Price">The unit price.</param>
/// <param name="Stock">The remaining stock, or <c>-1</c> for unlimited.</param>
public sealed record ShopOfferViewModel(string Name, int Price, int Stock)
{
    /// <summary>The stock caption.</summary>
    public string StockLabel => Stock < 0
        ? "∞"
        : Stock.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// The shop overlay.
/// </summary>
/// <remarks>
/// The shop purchase flow belongs to W8-H; the overlay is present, typed, and modal, and reports that the
/// session does not expose a shop rather than pretending a purchase succeeded.
/// </remarks>
public sealed class ShopOverlayViewModel : OverlayViewModel
{
    /// <summary>Creates the overlay.</summary>
    public ShopOverlayViewModel() =>
        BuyCommand = new RelayCommand(() => Notice = UiStrings.ShopUnavailable);

    /// <inheritdoc />
    public override string Title => "Shop";

    /// <summary>The shop's offers.</summary>
    public ObservableCollection<ShopOfferViewModel> Offers { get; } = [];

    /// <summary>The current notice.</summary>
    public string Notice { get; private set; } = UiStrings.ShopUnavailable;

    /// <summary>Buys the selected offer.</summary>
    public RelayCommand BuyCommand { get; }
}

/// <summary>
/// One party member row.
/// </summary>
/// <param name="Name">The member name.</param>
/// <param name="Level">The member level.</param>
/// <param name="HpPermille">The member health fill in <c>0..1000</c>.</param>
/// <param name="IsLeader">Whether the member leads the party.</param>
public sealed record PartyMemberViewModel(string Name, int Level, int HpPermille, bool IsLeader);

/// <summary>
/// The party overlay.
/// </summary>
public sealed class PartyOverlayViewModel : OverlayViewModel
{
    /// <summary>Creates the overlay.</summary>
    public PartyOverlayViewModel()
    {
        LeaveCommand = new RelayCommand(() => Notice = UiStrings.PartyUnavailable);
        Members.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasParty));
    }

    /// <inheritdoc />
    public override string Title => "Party";

    /// <summary>The party roster.</summary>
    public ObservableCollection<PartyMemberViewModel> Members { get; } = [];

    /// <summary>Returns whether the player is in a party.</summary>
    public bool HasParty => Members.Count > 0;

    /// <summary>The current notice.</summary>
    public string Notice { get; private set; } = UiStrings.PartyUnavailable;

    /// <summary>Leaves the party.</summary>
    public RelayCommand LeaveCommand { get; }
}

/// <summary>
/// The trade overlay.
/// </summary>
public sealed class TradeOverlayViewModel : OverlayViewModel
{
    private string _myOffer = string.Empty;
    private string _theirOffer = string.Empty;

    /// <summary>Creates the overlay.</summary>
    public TradeOverlayViewModel() =>
        ConfirmCommand = new RelayCommand(() => Notice = UiStrings.TradeUnavailable);

    /// <inheritdoc />
    public override string Title => "Trade";

    /// <summary>The other trader's name, or empty when no trade is open.</summary>
    public string PartnerName { get; init; } = string.Empty;

    /// <summary>The local offer summary.</summary>
    public string MyOffer
    {
        get => _myOffer;
        set => SetProperty(ref _myOffer, value ?? string.Empty);
    }

    /// <summary>The partner's offer summary.</summary>
    public string TheirOffer
    {
        get => _theirOffer;
        set => SetProperty(ref _theirOffer, value ?? string.Empty);
    }

    /// <summary>The current notice.</summary>
    public string Notice { get; private set; } = UiStrings.TradeUnavailable;

    /// <summary>Confirms the trade.</summary>
    public RelayCommand ConfirmCommand { get; }
}

/// <summary>
/// The settings overlay: audio, text scale, and HUD options.
/// </summary>
/// <remarks>
/// Only the text scale has a live effect in this package; audio and HUD preferences are collected here and
/// applied by the client host. The overlay is where a player changes them, not where they are persisted.
/// </remarks>
public sealed class SettingsOverlayViewModel : OverlayViewModel
{
    private readonly IShellAppearance _appearance;
    private double _textScalePercent;
    private int _masterVolume = 80;
    private int _musicVolume = 60;
    private int _effectsVolume = 80;
    private bool _showDamageNumbers = true;
    private bool _showChatTimestamps;

    /// <summary>Creates the overlay.</summary>
    /// <param name="appearance">The appearance service the text scale applies through.</param>
    /// <exception cref="ArgumentNullException"><paramref name="appearance"/> is <see langword="null"/>.</exception>
    public SettingsOverlayViewModel(IShellAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);

        _appearance = appearance;
        _textScalePercent = Math.Round(appearance.TextScale * 100);
        ApplyCommand = new RelayCommand(Apply);
        ResetCommand = new RelayCommand(Reset);
    }

    /// <inheritdoc />
    public override string Title => "Settings";

    /// <summary>The text scale as a percentage in <c>75..200</c>.</summary>
    public double TextScalePercent
    {
        get => _textScalePercent;
        set => SetProperty(ref _textScalePercent, Math.Clamp(value, 75, 200));
    }

    /// <summary>The master volume in <c>0..100</c>.</summary>
    public int MasterVolume
    {
        get => _masterVolume;
        set => SetProperty(ref _masterVolume, Math.Clamp(value, 0, 100));
    }

    /// <summary>The music volume in <c>0..100</c>.</summary>
    public int MusicVolume
    {
        get => _musicVolume;
        set => SetProperty(ref _musicVolume, Math.Clamp(value, 0, 100));
    }

    /// <summary>The effects volume in <c>0..100</c>.</summary>
    public int EffectsVolume
    {
        get => _effectsVolume;
        set => SetProperty(ref _effectsVolume, Math.Clamp(value, 0, 100));
    }

    /// <summary>Whether damage numbers are shown.</summary>
    public bool ShowDamageNumbers
    {
        get => _showDamageNumbers;
        set => SetProperty(ref _showDamageNumbers, value);
    }

    /// <summary>Whether chat lines show a timestamp.</summary>
    public bool ShowChatTimestamps
    {
        get => _showChatTimestamps;
        set => SetProperty(ref _showChatTimestamps, value);
    }

    /// <summary>The notice shown after applying.</summary>
    public string Notice { get; private set; } = string.Empty;

    /// <summary>Applies the settings.</summary>
    public RelayCommand ApplyCommand { get; }

    /// <summary>Resets the settings to their defaults.</summary>
    public RelayCommand ResetCommand { get; }

    private void Apply()
    {
        _appearance.SetTextScale(TextScalePercent / 100.0);
        Notice = UiStrings.SettingsApplied;
        OnPropertyChanged(nameof(Notice));
    }

    private void Reset()
    {
        TextScalePercent = 100;
        MasterVolume = 80;
        MusicVolume = 60;
        EffectsVolume = 80;
        ShowDamageNumbers = true;
        ShowChatTimestamps = false;
        Apply();
    }
}
