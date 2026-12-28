using CryBits.Client.Input;

namespace CryBits.Client.Tests.Input;

/// <summary>The data-driven action-map contract.</summary>
public sealed class InputActionMapTests
{
    [Fact]
    public void A_saved_file_that_still_names_the_key_screen_keeps_its_other_bindings()
    {
        var map = InputActionMap.Parse("Attack = Q\nKeyBindings = K");

        Assert.Equal(InputControl.Q, Assert.Single(map[InputAction.Attack].ToArray()).Control);
        Assert.DoesNotContain(
            InputControl.K,
            map.BoundActions.SelectMany(action => map[action].ToArray()).Select(binding => binding.Control)
        );
    }

    [Fact]
    public void Default_bindings_include_dropping_an_item()
    {
        Assert.True(InputActionMap.Default.IsBound(InputAction.DropItem));
        Assert.Equal(InputControl.Q, InputActionMap.Default[InputAction.DropItem][0].Control);
    }

    [Fact]
    public void Parse_ReadsActionsAndControlsInOrder()
    {
        var map = InputActionMap.Parse(
            """
            MoveUp = W, Up
            Attack = Mouse1, GamepadX
            """
        );

        var move = map[InputAction.MoveUp];
        Assert.Equal(2, move.Length);
        Assert.Equal(InputControl.W, move[0].Control);
        Assert.Equal(InputControl.ArrowUp, move[1].Control);
        Assert.Equal(InputControl.MouseLeft, map[InputAction.Attack][0].Control);
        Assert.Equal(InputControl.GamepadX, map[InputAction.Attack][1].Control);
    }

    [Fact]
    public void Parse_IsCaseInsensitiveAndAcceptsAliases()
    {
        var map = InputActionMap.Parse(
            """
            moveup = w, up
            Interact = return, esc, ctrl
            """
        );

        Assert.Equal(InputControl.W, map[InputAction.MoveUp][0].Control);
        Assert.Equal(InputControl.ArrowUp, map[InputAction.MoveUp][1].Control);
        Assert.Equal(InputControl.Enter, map[InputAction.Interact][0].Control);
        Assert.Equal(InputControl.Escape, map[InputAction.Interact][1].Control);
        Assert.Equal(InputControl.Control, map[InputAction.Interact][2].Control);
    }

    [Fact]
    public void Parse_ReadsTheDeadzone()
    {
        var map = InputActionMap.Parse(
            """
            deadzone = 0.35
            Attack = Space
            """
        );

        Assert.Equal(0.35f, map.Deadzone);
    }

    [Fact]
    public void Parse_LastLineWinsWhenAnActionRepeats()
    {
        var map = InputActionMap.Parse(
            """
            Attack = Q
            Attack = E, F
            """
        );

        var bindings = map[InputAction.Attack];
        Assert.Equal(2, bindings.Length);
        Assert.Equal(InputControl.E, bindings[0].Control);
        Assert.Equal(InputControl.F, bindings[1].Control);
    }

    [Fact]
    public void Parse_AnEmptyRightSideUnbindsTheAction()
    {
        var map = InputActionMap.Parse(
            """
            Attack = Q
            Attack =
            """
        );

        Assert.False(map.IsBound(InputAction.Attack));
        Assert.True(map[InputAction.Attack].IsEmpty);
    }

    [Fact]
    public void Parse_RejectsMalformedLinesWithTheLineNumber()
    {
        var exception = Assert.Throws<FormatException>(() =>
            InputActionMap.Parse(
                """
                Attack = Q
                this line has no separator
                """
            )
        );

        Assert.Contains("Line 2", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_RejectsAnUnknownAction()
    {
        var exception = Assert.Throws<FormatException>(() => InputActionMap.Parse("Teleport = Q"));

        Assert.Contains("Teleport", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_RejectsAnUnknownControl()
    {
        var exception = Assert.Throws<FormatException>(() => InputActionMap.Parse("Attack = Keyboard"));

        Assert.Contains("Keyboard", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_RejectsAnOutOfRangeDeadzone()
    {
        Assert.Throws<FormatException>(() => InputActionMap.Parse("deadzone = 2"));
        Assert.Throws<FormatException>(() => InputActionMap.Parse("deadzone = not-a-number"));
    }

    [Fact]
    public void Parse_RejectsANumericName()
    {
        Assert.Throws<FormatException>(() => InputActionMap.Parse("Attack = 3"));
        Assert.Throws<FormatException>(() => InputActionMap.Parse("13 = Q"));
        Assert.Throws<FormatException>(() => InputActionMap.Parse("Attack = None"));
    }

    [Fact]
    public void Parse_RejectsACombinedOrNumericEnumName()
    {
        Assert.Throws<FormatException>(() => InputActionMap.Parse("MoveUp,Attack = Q"));
        Assert.Throws<FormatException>(() => InputActionMap.Parse("Attack = A, 23"));
        Assert.False(InputControlExtensions.TryParse("A,B", out _));
        Assert.False(InputControlExtensions.TryParse("23", out _));
        Assert.False(InputControlExtensions.TryParse("MoveUp", out _));
        Assert.True(InputControlExtensions.TryParse("GamepadA", out var gamepad));
        Assert.Equal(InputControl.GamepadA, gamepad);
    }

    [Fact]
    public void ToText_RoundTripsADeadzoneExactly()
    {
        var map = InputActionMap.Empty.WithDeadzone(0.123456789f).WithBinding(InputAction.Attack, InputControl.Q);

        var reparsed = InputActionMap.Parse(map.ToText());

        Assert.Equal(map.Deadzone, reparsed.Deadzone);
        Assert.Equal(map.ToText(), reparsed.ToText());
    }

    [Fact]
    public void TryParse_ReturnsAnErrorInsteadOfThrowing()
    {
        var parsed = InputActionMap.TryParse("Attack = Q\nbad line", out var map, out var error);

        Assert.False(parsed);
        Assert.Null(map);
        Assert.NotNull(error);
    }

    [Fact]
    public void ToText_RoundTripsTheDefaultMap()
    {
        var map = InputActionMap.Default;

        var reparsed = InputActionMap.Parse(map.ToText());

        Assert.Equal(map.Deadzone, reparsed.Deadzone);
        Assert.Equal(map.ToText(), reparsed.ToText());
        Assert.Equal(InputControl.W, reparsed[InputAction.MoveUp][0].Control);
    }

    [Fact]
    public void Default_BindsMovementAttackAndTheHotbar()
    {
        var map = InputActionMap.Default;

        Assert.True(map.IsBound(InputAction.MoveUp));
        Assert.True(map.IsBound(InputAction.Attack));
        Assert.True(map.IsBound(InputAction.Hotbar1));
        Assert.True(map.IsBound(InputAction.Hotbar0));
        Assert.Equal(10, InputActions.Hotbar.Length);
        Assert.Equal(InputControl.Digit0, map[InputAction.Hotbar0][0].Control);
        Assert.Contains(map[InputAction.MoveUp].ToArray(), binding =>
            binding.Control == InputControl.GamepadLeftStickUp
        );
    }

    [Fact]
    public void WithBinding_ReturnsANewMap()
    {
        var map = InputActionMap.Empty;

        var bound = map.WithBinding(InputAction.Attack, InputControl.Q);

        Assert.False(map.IsBound(InputAction.Attack));
        Assert.True(bound.IsBound(InputAction.Attack));
        Assert.Equal(InputControl.Q, bound[InputAction.Attack][0].Control);
    }

    [Fact]
    public void WithBinding_RejectsNoneAndDuplicates()
    {
        var map = InputActionMap.Empty.WithBinding(InputAction.Attack, InputControl.Q);

        Assert.Throws<ArgumentException>(() => map.WithBinding(InputAction.None, InputControl.Q));
        Assert.Throws<ArgumentException>(() => map.WithBinding(InputAction.Attack, InputControl.None));
        Assert.Throws<ArgumentException>(() => map.WithBinding(InputAction.Attack, InputControl.Q));
    }

    [Fact]
    public void ReplaceBinding_ReplacesEveryControlOfOneActionOnly()
    {
        var map = InputActionMap.Default;

        var replaced = map.ReplaceBinding(InputAction.Attack, InputControl.Q);

        Assert.NotSame(map, replaced);
        var binding = Assert.Single(replaced[InputAction.Attack].ToArray());
        Assert.Equal(InputControl.Q, binding.Control);
        Assert.Contains(map[InputAction.Attack].ToArray(), binding => binding.Control == InputControl.MouseLeft);
        Assert.DoesNotContain(replaced[InputAction.Attack].ToArray(), binding =>
            binding.Control == InputControl.MouseLeft
        );
        Assert.True(replaced.IsBound(InputAction.MoveUp));
        Assert.Equal(map[InputAction.MoveUp].ToArray(), replaced[InputAction.MoveUp].ToArray());
        Assert.Throws<ArgumentException>(() => map.ReplaceBinding(InputAction.None, InputControl.Q));
        Assert.Throws<ArgumentException>(() => map.ReplaceBinding(InputAction.Attack, InputControl.None));
    }

    [Fact]
    public void WithoutBindings_ReturnsANewMap()
    {
        var map = InputActionMap.Default;

        var unbound = map.WithoutBindings(InputAction.Attack);

        Assert.True(map.IsBound(InputAction.Attack));
        Assert.False(unbound.IsBound(InputAction.Attack));
    }

    [Fact]
    public void WithDeadzone_ReturnsANewValidatedMap()
    {
        var map = InputActionMap.Empty;

        var changed = map.WithDeadzone(0.5f);

        Assert.Equal(InputActionMap.DefaultDeadzone, map.Deadzone);
        Assert.Equal(0.5f, changed.Deadzone);
        Assert.Throws<ArgumentOutOfRangeException>(() => map.WithDeadzone(1.5f));
    }

    [Fact]
    public void IsActive_UsesAnyBinding()
    {
        var map = InputActionMap.Parse("Attack = Q, GamepadX");
        var sample = new InputSample([InputControl.GamepadX]);

        Assert.True(map.IsActive(InputAction.Attack, sample));
        Assert.False(map.IsActive(InputAction.Interact, sample));
    }

    [Fact]
    public void WithNewDefaults_AddsMissingModuleActionEvenWhenDefaultControlIsShared()
    {
        var mine = new InputAction("mygame.mine");
        var saved = InputActionMap.Default;
        var defaults = InputActionMap.Default.WithBinding(mine, InputControl.E);

        var merged = saved.WithNewDefaults(defaults);

        Assert.True(merged.IsBound(mine));
        Assert.Equal(InputControl.E, merged[mine][0].Control);
        Assert.Equal(InputControl.E, merged[InputAction.Interact][0].Control);
    }
}
