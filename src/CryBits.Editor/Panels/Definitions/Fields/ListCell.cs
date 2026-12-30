using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>One cell of a list row: its column and the field that edits it.</summary>
internal sealed record ListCell(int Index, PropertyGridListColumn Column, FieldViewModel Field);
