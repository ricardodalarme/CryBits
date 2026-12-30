namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>How often one item came out of the test rolls.</summary>
internal sealed record LootBar(string Name, string Count, double Share)
{
    public override string ToString() => $"{Name}: {Count}";
}
