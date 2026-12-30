namespace CryBits.Editor.Panels.Usage;

/// <summary>Something shown by <see cref="AssetUsageListView"/>: the documents that use one thing, as links.</summary>
public interface IUsageRows
{
    /// <summary>One row per use.</summary>
    IReadOnlyList<UsageRow> Rows { get; }
}
