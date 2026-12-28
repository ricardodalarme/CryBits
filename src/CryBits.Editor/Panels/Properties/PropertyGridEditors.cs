using Avalonia.PropertyGrid.Controls;

namespace CryBits.Editor.Panels.Properties;

/// <summary>Installs the editor's cell-edit factories on a property grid.</summary>
public static class PropertyGridEditors
{
    /// <summary>Adds the searchable reference picker and the commit-on-blur text and number editors.</summary>
    /// <param name="grid">The property grid to configure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="grid"/> is <see langword="null"/>.</exception>
    public static void Install(PropertyGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        grid.Factories.AddFactory(new DefinitionListCellEditFactory());
        grid.Factories.AddFactory(new ReferencePickerCellEditFactory());
        grid.Factories.AddFactory(new FlagsCellEditFactory());
        grid.Factories.AddFactory(new CommitTextCellEditFactory());
        grid.Factories.AddFactory(new CommitIntegerCellEditFactory());
    }
}
