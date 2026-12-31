namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>One option of a choice, as it reads and as it is written.</summary>
internal sealed record ChoiceOption(string Label, object Value)
{
    public override string ToString() => Label;
}
