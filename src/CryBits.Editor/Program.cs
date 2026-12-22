namespace CryBits.Editors;

/// <summary>
/// The desktop entry point for the content editors.
/// </summary>
internal static class Program
{
    /// <summary>Starts the Avalonia editor application.</summary>
    /// <param name="args">The process arguments.</param>
    /// <returns>The process exit code.</returns>
    [STAThread]
    public static int Main(string[] args) => EditorApplication.Run(args);
}
