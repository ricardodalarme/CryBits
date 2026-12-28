using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Tests;

/// <summary>
/// The generic immutable-record adapter: reading, writing without in-place mutation, validation and
/// read-only fields.
/// </summary>
public sealed class ImmutableRecordAdapterTests
{
    [Fact]
    public void Adapter_ExposesFieldsWithTheirMetadata()
    {
        var original = new SampleRecord("Anvil", 3, SampleMood.Calm);
        var adapter = CreateAdapter(original, static (_, _) => null);

        var properties = TypeDescriptor.GetProperties(adapter);
        Assert.Equal(
            ["Count", "Mood", "Name"],
            properties.Cast<PropertyDescriptor>().Select(static p => p.Name).Order()
        );

        var name = properties["Name"]!;
        Assert.Equal("Display name", name.DisplayName);
        Assert.Equal("General", name.Category);
        Assert.Equal("Checks the row tooltip.", name.Description);
        Assert.Equal(typeof(string), name.PropertyType);
        Assert.Equal("Anvil", name.GetValue(adapter));
    }

    [Fact]
    public void Writing_CallsTheSetterWithTheCurrentRecordAndNeverMutatesItInPlace()
    {
        var original = new SampleRecord("Anvil", 3, SampleMood.Calm);
        var seen = new List<(SampleRecord Current, object? Value)>();
        var adapter = CreateAdapter(original, (current, value) =>
        {
            var record = (SampleRecord)current;
            seen.Add((record, value));
            return record with { Name = (string)value! };
        });

        var name = TypeDescriptor.GetProperties(adapter)["Name"]!;
        name.SetValue(adapter, "Hammer");

        var (current, value) = Assert.Single(seen);
        Assert.Same(original, current);
        Assert.Equal("Anvil", current.Name);
        Assert.Equal("Hammer", value);
        Assert.Equal("Anvil", original.Name);
        Assert.Equal(new SampleRecord("Hammer", 3, SampleMood.Calm), adapter.Value);
        Assert.Equal("Hammer", name.GetValue(adapter));
    }

    [Fact]
    public void RejectedWrite_LeavesTheAdapterOnThePreviousRecord()
    {
        var original = new SampleRecord("Anvil", 3, SampleMood.Calm);
        var adapter = CreateAdapter(original, static (_, value) =>
            throw new ArgumentException(FormattableString.Invariant($"Rejected '{value}'."))
        );

        var name = TypeDescriptor.GetProperties(adapter)["Name"]!;
        var exception = Assert.Throws<ArgumentException>(() => name.SetValue(adapter, "Bad"));

        Assert.Contains("Rejected", exception.Message, StringComparison.Ordinal);
        Assert.Same(original, adapter.Value);
    }

    [Fact]
    public void ReadOnlyField_RejectsWritesWithoutCallingAnySetter()
    {
        var calls = 0;
        var original = new SampleRecord("Anvil", 3, SampleMood.Calm);
        var fields = new[]
        {
            new PropertyGridField
            {
                Name = "Name",
                DisplayName = "Name",
                ValueType = typeof(string),
                Getter = static value => ((SampleRecord)value).Name,
            },
        };
        var adapter = new ImmutableRecordAdapter(original, fields);

        var descriptor = TypeDescriptor.GetProperties(adapter)["Name"]!;
        Assert.True(descriptor.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => descriptor.SetValue(adapter, "Hammer"));
        Assert.Same(original, adapter.Value);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void ValidationAttribute_IsVisibleOnTheDescriptor()
    {
        var adapter = CreateAdapter(new SampleRecord("Anvil", 3, SampleMood.Calm), static (current, value) =>
            ((SampleRecord)current) with
            {
                Count = (int)value!,
            }
        );

        var count = TypeDescriptor.GetProperties(adapter)["Count"]!;
        var range = Assert.IsType<RangeAttribute>(Assert.Single(count.Attributes.OfType<RangeAttribute>()));
        Assert.Equal(1, range.Minimum);
        Assert.Equal(99, range.Maximum);
    }

    [Fact]
    public void UpdateValue_RefreshesReadsWithoutCallingSetters()
    {
        var calls = 0;
        var adapter = CreateAdapter(new SampleRecord("Anvil", 3, SampleMood.Calm), (current, value) =>
        {
            calls++;
            return current;
        });

        adapter.UpdateValue(new SampleRecord("Anvil", 4, SampleMood.Bright));

        Assert.Equal(4, TypeDescriptor.GetProperties(adapter)["Count"]!.GetValue(adapter));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void DuplicateFieldNames_AreRejected()
    {
        var field = new PropertyGridField
        {
            Name = "Name",
            DisplayName = "Name",
            ValueType = typeof(string),
            Getter = static _ => string.Empty,
        };

        Assert.Throws<ArgumentException>(() =>
            new ImmutableRecordAdapter(new SampleRecord("Anvil", 3, SampleMood.Calm), [field, field])
        );
    }

    private static ImmutableRecordAdapter CreateAdapter(SampleRecord record, Func<object, object?, object?> set)
    {
        PropertyGridField[] fields =
        [
            new()
            {
                Name = "Name",
                DisplayName = "Display name",
                Description = "Checks the row tooltip.",
                ValueType = typeof(string),
                Getter = static value => ((SampleRecord)value).Name,
                Setter = set,
            },
            new()
            {
                Name = "Count",
                DisplayName = "Count",
                Category = "Numbers",
                ValueType = typeof(int),
                Getter = static value => ((SampleRecord)value).Count,
                Setter = set,
                Attributes = [new RangeAttribute(1, 99)],
            },
            new()
            {
                Name = "Mood",
                DisplayName = "Mood",
                Category = "Numbers",
                ValueType = typeof(SampleMood),
                Getter = static value => ((SampleRecord)value).Mood,
                Setter = set,
            },
        ];

        return new ImmutableRecordAdapter(record, fields);
    }

    private enum SampleMood
    {
        Calm = 0,
        Bright = 1,
    }

    private sealed record SampleRecord(string Name, int Count, SampleMood Mood);
}
