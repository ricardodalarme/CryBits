namespace CryBits.Editor;

/// <summary>
/// The desktop entry point for the content editors.
/// </summary>
internal static class Program
{
    /// <summary>Starts the desktop editor, or the headless agent host with <c>--agent</c>.</summary>
    /// <param name="args">The process arguments.</param>
    /// <returns>The process exit code.</returns>
    [STAThread]
    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--agent", StringComparer.Ordinal))
        {
            return await Panels.Agent.EditorAgentHost.RunAsync(args).ConfigureAwait(false);
        }

        return EditorApplication.Run(args);
    }
}
