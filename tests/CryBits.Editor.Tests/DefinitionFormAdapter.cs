using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Tests;

/// <summary>Reads a form's fields by property name, as a property grid does.</summary>
internal static class DefinitionFormAdapter
{
    extension(DefinitionForm form)
    {
        public ImmutableRecordAdapter Adapter => new(form.Record!, form.Fields);
    }
}
