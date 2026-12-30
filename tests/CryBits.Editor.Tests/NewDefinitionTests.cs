using System.Text.Json;
using CryBits.Content.Catalogs;
using CryBits.Content.Serialization;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Tests;

public sealed class NewDefinitionTests
{
    // A file the editor writes must open again, also when the author only gave the new entry a name.
    [Fact]
    public void Every_new_definition_can_be_read_back()
    {
        var failures = new List<string>();
        foreach (var list in ContentType.BuiltIn)
        {
            var form = new DefinitionForm(list.RecordType, EditorTestData.Session(), DefinitionFormRegistry.Default);
            try
            {
                form.StartNew();
                var json = JsonSerializer.Serialize(form.Record, list.RecordType, ContentJson.Options());
                JsonSerializer.Deserialize(json, list.RecordType, ContentJson.Options());
            }
            catch (Exception exception)
            {
                failures.Add($"{list.Name}: {exception.Message}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
