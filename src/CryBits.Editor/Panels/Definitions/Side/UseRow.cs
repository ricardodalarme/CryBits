namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>One document that names the definition; a click opens it.</summary>
internal sealed record UseRow(string Name, string Kind, RelayCommand OpenCommand);
