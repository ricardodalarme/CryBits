namespace CryBits.Editor.Panels.Maps;

/// <summary>One labelled value of the selected cell.</summary>
/// <param name="Label">What the value is.</param>
/// <param name="Value">The value as the author reads it.</param>
public sealed record MapCellRow(string Label, string Value);
