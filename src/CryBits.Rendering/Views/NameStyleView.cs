namespace CryBits.Rendering.Views;

/// <summary>How events changed a player's name.</summary>
/// <param name="Title">The key of the words under the name, or empty for none.</param>
/// <param name="Color">The colour as <c>0xFFRRGGBB</c>, or zero for the usual one.</param>
public readonly record struct NameStyleView(string Title, uint Color);
