using CryBits.Client.Chat;
using CryBits.Client.Commands;
using CryBits.Client.Interface;
using CryBits.Client.Screens;
using CryBits.Rendering.Views;

namespace CryBits.Client.Items;

/// <summary>
/// The item grids as one: only one request changes them at a time, each shows why it waits or what went
/// wrong, and an item dragged from one to another reaches whoever takes that move.
/// </summary>
public sealed class ItemGrids(ScreenContext context) : ScreenPart(context), IGridKeysTarget
{
    private readonly Dictionary<ItemGridKind, GridState> _gridStates = [];
    private readonly Dictionary<(string From, string To), Func<ItemGridDrop, bool>> _moves = [];
    private readonly List<Func<object?>> _watched = [];

    /// <summary>The one of this window list.</summary>
    public static ItemGrids Of(ScreenContext context) => context.Shared(static c => new ItemGrids(c));

    /// <inheritdoc />
    string IGridKeysTarget.InventoryGrid => ItemGridNames.Inventory;

    /// <inheritdoc />
    string IGridKeysTarget.HotbarGrid => ItemGridNames.Hotbar;

    /// <summary>Raised when a request ended, one way or the other.</summary>
    public event Action? Settled;

    /// <summary>Watches something of a grid's owner that changes when the server answers a request.</summary>
    /// <param name="stamp">The owner's value whose change ends the wait.</param>
    public void Watch(Func<object?> stamp)
    {
        ArgumentNullException.ThrowIfNull(stamp);
        _watched.Add(stamp);
    }

    /// <summary>Says who takes an item dragged from one grid to another.</summary>
    /// <param name="from">The list name of the grid the drag starts in.</param>
    /// <param name="to">The list name of the grid it ends on.</param>
    /// <param name="move">What the drop does.</param>
    public void Take(string from, string to, Func<ItemGridDrop, bool> move) => _moves.Add((from, to), move);

    /// <summary>Applies one drag-and-drop between grid cells.</summary>
    /// <param name="drop">The source and target cells.</param>
    /// <returns><see langword="true"/> when a request or local change was started.</returns>
    public bool Apply(ItemGridDrop drop)
    {
        ArgumentNullException.ThrowIfNull(drop);
        return !IsAnyWaiting() && _moves.TryGetValue((drop.SourceGrid, drop.TargetGrid), out var move) && move(drop);
    }

    /// <summary>Makes a list a grid: it takes drops and locks while it waits.</summary>
    /// <param name="bindings">Where the list is declared.</param>
    /// <param name="list">The list name.</param>
    /// <param name="grid">Which grid it is.</param>
    /// <param name="prefix">The start of its status and waiting names.</param>
    /// <param name="hint">What its status says when there is nothing to report.</param>
    public void Declare(InterfaceBindings bindings, string list, ItemGridKind grid, string prefix, Func<string> hint)
    {
        bindings.Values[prefix + ".status"] = () => Status(grid, hint);
        bindings.Flags[prefix + ".waiting"] = () => IsWaiting(grid);
        bindings.GridDrops[list] = drop => Apply(drop);
        bindings.GridWaiting[list] = () => IsWaiting(grid);
    }

    /// <summary>Whether one grid waits for the server.</summary>
    /// <param name="grid">The grid.</param>
    public bool IsWaiting(ItemGridKind grid) => State(grid).Waiting;

    /// <summary>Why one grid waits or what went wrong, or else its hint.</summary>
    /// <param name="grid">The grid.</param>
    /// <param name="hint">The hint.</param>
    public string Status(ItemGridKind grid, Func<string> hint)
    {
        ArgumentNullException.ThrowIfNull(hint);
        var state = State(grid);
        return state.Waiting ? state.Pending
            : state.Message.Length > 0 ? state.Message
            : hint();
    }

    /// <summary>Says something about a grid without a request.</summary>
    /// <param name="grid">The grid.</param>
    /// <param name="message">What to show.</param>
    public void Say(ItemGridKind grid, string message)
    {
        if (!IsAnyWaiting())
        {
            State(grid).Message = message;
        }
    }

    /// <summary>Refuses a move the client can tell is wrong.</summary>
    /// <param name="grid">The grid that says why.</param>
    /// <param name="message">Why.</param>
    /// <returns>Always <see langword="false"/>.</returns>
    public bool Refuse(ItemGridKind grid, string message)
    {
        if (OnRefused(message))
        {
            Context.State<ChatLog>().Add(message);
        }
        else
        {
            State(grid).Message = message;
        }

        return false;
    }

    /// <summary>Puts on the item of one bag slot.</summary>
    /// <param name="index">The zero-based bag slot.</param>
    /// <returns><see langword="true"/> when the request was started.</returns>
    public bool Equip(int index)
    {
        if (
            Context.Self?.Inventory is not { } inventory
            || !TrySlot(inventory, index, out var slot)
            || slot.IsEmpty
            || !Context.Content.Definitions.Items.TryGet(slot.Item, out var item)
            || item.EquipSlot is null
        )
        {
            return false;
        }

        return Send([ItemGridKind.Inventory, ItemGridKind.Equipment], () =>
            new ItemSender(Context.Session.Commands).EquipAsync(index)
        );
    }

    /// <summary>Reads one bag slot, if the bag has it.</summary>
    /// <param name="inventory">The bag.</param>
    /// <param name="index">The zero-based slot.</param>
    /// <param name="slot">What is in it.</param>
    public static bool TrySlot(InventoryView inventory, int index, out InventorySlotView slot)
    {
        if (index < 0 || index >= inventory.Slots.Length)
        {
            slot = InventorySlotView.Empty;
            return false;
        }

        slot = inventory[index];
        return true;
    }

    /// <summary>Sends one request that changes some grids, which wait until the change arrives.</summary>
    /// <param name="grids">The grids that change.</param>
    /// <param name="request">The request.</param>
    /// <param name="onSent">What to do once the server took it.</param>
    /// <returns><see langword="false"/> while an earlier request is still waiting.</returns>
    public bool Send(IReadOnlyList<ItemGridKind> grids, Func<Task<ClientCommandResult>> request, Action? onSent = null)
    {
        if (IsAnyWaiting())
        {
            return false;
        }

        var stamp = Stamp();
        var now = Environment.TickCount64;
        foreach (var grid in grids)
        {
            var state = State(grid);
            state.Waiting = true;
            state.Pending = Context.Texts.Local("ui.common.waiting", "Waiting for the server...");
            state.Message = string.Empty;
            state.Since = now;
            state.Stamp = stamp;
        }

        _ = Context.Requests.Run(() => CompleteGridRequestAsync(grids, request, onSent));
        return true;
    }

    private async Task CompleteGridRequestAsync(
        IReadOnlyList<ItemGridKind> grids,
        Func<Task<ClientCommandResult>> request,
        Action? onSent
    )
    {
        ClientCommandResult result;
        try
        {
            result = await request();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            result = ClientCommandResult.Fail(exception.Message);
        }

        if (!result.Succeeded)
        {
            RefuseGrids(grids, Context.Texts.Friendly(result.Error!), log: true);
            return;
        }

        onSent?.Invoke();
    }

    /// <inheritdoc />
    public override void Update()
    {
        if (!IsAnyWaiting())
        {
            return;
        }

        var stamp = Stamp();
        var now = Environment.TickCount64;
        foreach (var state in _gridStates.Values)
        {
            if (!state.Waiting)
            {
                continue;
            }

            if (!SameStamp(state.Stamp, stamp))
            {
                state.Waiting = false;
                state.Pending = string.Empty;
                Settled?.Invoke();
            }
            else if (now - state.Since > 5000)
            {
                state.Waiting = false;
                state.Pending = string.Empty;
                state.Message = Context.Texts.Local("ui.common.timeout", "The server did not answer.");
                Settled?.Invoke();
            }
        }
    }

    /// <inheritdoc />
    public override bool OnRefused(string reason)
    {
        var refused = false;
        foreach (var state in _gridStates.Values)
        {
            if (!state.Waiting)
            {
                continue;
            }

            refused = true;
            state.Waiting = false;
            state.Pending = string.Empty;
            state.Message = reason;
        }

        Settled?.Invoke();
        return refused;
    }

    private void RefuseGrids(IReadOnlyList<ItemGridKind> grids, string message, bool log)
    {
        Settled?.Invoke();
        foreach (var grid in grids)
        {
            var state = State(grid);
            state.Waiting = false;
            state.Pending = string.Empty;
            state.Message = message;
        }

        if (log && message.Length > 0)
        {
            Context.State<ChatLog>().Add(message);
        }
    }

    /// <summary>Whether any grid waits for the server.</summary>
    public bool IsAnyWaiting()
    {
        foreach (var state in _gridStates.Values)
        {
            if (state.Waiting)
            {
                return true;
            }
        }

        return false;
    }

    // What the server may change in answer: a request is over when one of these is new.
    private object?[] Stamp() =>
        [Context.Self?.Inventory, Context.Self?.Equipment, Context.Self?.Hotbar, .. _watched.Select(stamp => stamp())];

    private static bool SameStamp(object?[] left, object?[] right) => left.SequenceEqual(right);

    private GridState State(ItemGridKind grid)
    {
        if (!_gridStates.TryGetValue(grid, out var state))
        {
            state = new GridState();
            _gridStates.Add(grid, state);
        }

        return state;
    }

    private sealed class GridState
    {
        public bool Waiting;
        public string Pending = string.Empty;
        public string Message = string.Empty;
        public long Since;
        public object?[] Stamp = [];
    }
}
