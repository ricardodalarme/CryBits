namespace CryBits.Editor.Panels.Rules;

/// <summary>A name offered for the formula, as a button that inserts it.</summary>
/// <param name="Name">What is inserted.</param>
/// <param name="Description">What the name reads.</param>
/// <param name="InsertCommand">Inserts it.</param>
public sealed record FormulaChip(string Name, string Description, RelayCommand InsertCommand)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}
