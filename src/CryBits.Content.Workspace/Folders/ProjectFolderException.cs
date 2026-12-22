namespace CryBits.Content.Workspace.Folders;

/// <summary>A project folder cannot be read or written. The message says what is wrong and where.</summary>
public sealed class ProjectFolderException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ProjectFolderException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>Files that a save would write were changed by another program. Nothing was written.</summary>
public sealed class ProjectFolderChangedException : Exception
{
    /// <summary>Creates the exception for the changed files, relative to the project folder.</summary>
    public ProjectFolderChangedException(IReadOnlyList<string> files)
        : base($"Changed outside the editor: {string.Join(", ", files)}.")
    {
        Files = files;
    }

    /// <summary>The changed files, relative to the project folder.</summary>
    public IReadOnlyList<string> Files { get; }
}
