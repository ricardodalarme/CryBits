namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>An item the example character may wear.</summary>
internal sealed record GearChoice(Guid? Id, string Name)
{
    public override string ToString() => Name;
}
