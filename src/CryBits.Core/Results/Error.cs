namespace CryBits.Core.Results;

/// <summary>
/// A stable, machine-readable failure reason.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Code"/> is a stable identifier such as <c>content.item.missing</c>; clients and tests may
/// switch on it. <see cref="Message"/> is human-readable text and may be reworded without breaking
/// behavior. Neither value is localized in the simulation.
/// </para>
/// <para>
/// Errors describe expected failures. They are returned inside a <see cref="Result"/>, never thrown.
/// </para>
/// </remarks>
/// <param name="Code">The stable reason code.</param>
/// <param name="Message">The human-readable description.</param>
public readonly record struct Error(string Code, string Message);
