using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>One cell of a list row: its column and the field that edits it.</summary>
internal sealed record ListCell(int Index, FormColumn Column, FieldViewModel Field);
