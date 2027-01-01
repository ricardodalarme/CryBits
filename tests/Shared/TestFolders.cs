/// <summary>Cleans up the temporary folders tests make.</summary>
internal static class TestFolders
{
    /// <summary>
    /// Deletes a temporary folder. Windows refuses while a background read or a database still has a file
    /// open, so this retries, and then leaves the folder to the system rather than fail a test that passed.
    /// </summary>
    /// <param name="path">The folder.</param>
    public static void Delete(string path)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }
}
