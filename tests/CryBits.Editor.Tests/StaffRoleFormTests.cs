using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.PropertyGrid.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Tests;

/// <summary>Verifies staff rights render and edit as a combined flags field.</summary>
public sealed class StaffRoleFormTests
{
    [Fact]
    public void Staff_rights_are_a_flags_field_that_accepts_combined_values_and_rejects_unknown_bits()
    {
        var fields = DefinitionFormSchema.Auto(typeof(StaffRoleDefinition)).Fields;
        var rightsField = fields.Single(static field => field.Name == "Rights");
        Assert.Equal(DefinitionFieldKind.Flags, rightsField.Kind);

        var form = new DefinitionForm(typeof(StaffRoleDefinition), EditorTestData.Session());
        form.StartNew();
        form.SetValue("Rights", StaffRight.Mute | StaffRight.ReadReports);
        Assert.Equal(StaffRight.Mute | StaffRight.ReadReports, ((StaffRoleDefinition)form.Record!).Rights);

        form.SetValue("Rights", StaffRight.Mute | StaffRight.ReadReports | StaffRight.Kick);
        Assert.Equal(
            StaffRight.Mute | StaffRight.ReadReports | StaffRight.Kick,
            ((StaffRoleDefinition)form.Record!).Rights
        );

        var invalid = Assert.Throws<ArgumentException>(() => form.SetValue("Rights", (StaffRight)9999));
        Assert.Contains("not one of its flags", invalid.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            StaffRight.Mute | StaffRight.ReadReports | StaffRight.Kick,
            ((StaffRoleDefinition)form.Record!).Rights
        );
    }

    [Fact]
    public Task Flags_field_shows_no_none_flag_and_combines_two_rights() =>
        AvaloniaTestHost.RunAsync(() =>
        {
            var form = new DefinitionForm(typeof(StaffRoleDefinition), EditorTestData.Session());
            form.StartNew();
            form.SetValue("Rights", StaffRight.Mute | StaffRight.ReadReports);

            var grid = new PropertyGrid { Width = 700, Height = 700 };
            PropertyGridEditors.Install(grid);
            grid.DataContext = form.Adapter;
            var window = new Window
            {
                Content = grid,
                Width = 800,
                Height = 800,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            var cell = CellFor(grid, "Rights");
            Assert.NotNull(cell);
            var boxes = cell!.GetVisualDescendants().OfType<CheckBox>().ToArray();
            Assert.NotEmpty(boxes);
            Assert.DoesNotContain(boxes, static box =>
                string.Equals(box.Content as string, "None", StringComparison.Ordinal)
            );
            var labels = string.Join("|", boxes.Select(static box => box.Content?.ToString()));
            Assert.True(
                boxes.Any(static box => string.Equals(box.Content as string, "Mute", StringComparison.Ordinal)),
                labels
            );
            Assert.True(
                boxes
                    .Single(static box => string.Equals(box.Content as string, "Mute", StringComparison.Ordinal))
                    .IsChecked,
                labels
            );
            Assert.True(
                boxes.Any(static box => string.Equals(box.Content as string, "Read Reports", StringComparison.Ordinal)),
                labels
            );
            Assert.True(
                boxes
                    .Single(static box =>
                        string.Equals(box.Content as string, "Read Reports", StringComparison.Ordinal)
                    )
                    .IsChecked,
                labels
            );
            Assert.True(
                boxes.Any(static box => string.Equals(box.Content as string, "Kick", StringComparison.Ordinal)),
                labels
            );
            var kick = boxes.Single(static box =>
                string.Equals(box.Content as string, "Kick", StringComparison.Ordinal)
            );
            Assert.False(kick.IsChecked);

            kick.IsChecked = true;
            AvaloniaTestHost.Pump();

            Assert.Equal(
                StaffRight.Mute | StaffRight.ReadReports | StaffRight.Kick,
                ((StaffRoleDefinition)form.Record!).Rights
            );

            window.Close();
            AvaloniaTestHost.Pump();
            return Task.CompletedTask;
        });

    [Fact]
    public void Flags_control_skips_named_composites_and_handles_a_high_unsigned_bit()
    {
        var control = new FlagsFieldControl(
            typeof(CombinedFlags),
            "Flags",
            CombinedFlags.Both | CombinedFlags.High | CombinedFlags.HighUnsigned
        );
        var boxes = control.Children.OfType<CheckBox>().ToArray();
        Assert.Equal(4, boxes.Length);
        Assert.DoesNotContain(boxes, static box =>
            string.Equals(box.Content as string, "None", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(boxes, static box =>
            string.Equals(box.Content as string, "Both", StringComparison.Ordinal)
        );
        Assert.True(
            control.Value is CombinedFlags flags
                && flags.HasFlag(CombinedFlags.A)
                && flags.HasFlag(CombinedFlags.B)
                && flags.HasFlag(CombinedFlags.High)
                && flags.HasFlag(CombinedFlags.HighUnsigned)
        );

        boxes.Single(static box => string.Equals(box.Content as string, "A", StringComparison.Ordinal)).IsChecked =
            false;
        Assert.Equal(CombinedFlags.B | CombinedFlags.High | CombinedFlags.HighUnsigned, (CombinedFlags)control.Value);
    }

    [Flags]
    private enum CombinedFlags : ulong
    {
        None = 0,
        A = 1,
        B = 2,
        Both = A | B,
        High = 0x8000_0000_0000_0000UL,
        HighUnsigned = 4,
    }

    private static Control? CellFor(Visual root, string displayName)
    {
        foreach (
            var label in root.GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(block => !block.Classes.Contains("Header") && DisplayText(block) == displayName)
        )
        {
            if (label.Parent is not Grid grid)
            {
                continue;
            }

            var row = Grid.GetRow(label);
            var cell = grid
                .Children.OfType<Control>()
                .FirstOrDefault(child =>
                    !ReferenceEquals(child, label) && Grid.GetRow(child) == row && Grid.GetColumn(child) == 1
                );
            if (cell is not null)
            {
                return cell;
            }
        }

        return null;
    }

    private static string DisplayText(TextBlock block) =>
        !string.IsNullOrEmpty(block.Text)
            ? block.Text
            : string.Concat(block.Inlines?.OfType<Run>().Select(static run => run.Text) ?? []);
}
