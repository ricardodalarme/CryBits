using CryBits.Client.Interface;
using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Contracts.Components;

namespace CryBits.Client;

/// <summary>The dynamic content-defined vital bar bindings.</summary>
public sealed partial class ClientScreens
{
    private Func<string>? ResolveDynamicValue(string name) =>
        TryParseVitalName(name, "value", out var key)
            ? () => VitalText(key)
            : null;

    private Func<double>? ResolveDynamicPercent(string name) =>
        TryParseVitalName(name, "percent", out var key)
            ? () => VitalPercent(key)
            : null;

    private Func<bool>? ResolveDynamicFlag(string name) =>
        TryParseVitalName(name, "visible", out var key)
            ? () => TryVital(key, out _, out _)
            : null;

    private IReadOnlyList<ListEntry> VitalRows()
    {
        var all = Content.Definitions.Vitals.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        var rows = new List<ListEntry>(count);
        for (var index = 0; index < count; index++)
        {
            var key = all[index].Key;
            rows.Add(new ListEntry(
                VitalText(key),
                static () => { },
                Bar: new ListBar(VitalPercent(key), all[index].Color)));
        }

        return rows;
    }

    private string VitalText(string key)
    {
        if (!TryVital(key, out var definition, out var index) || definition is null)
        {
            return string.Empty;
        }

        var current = Player?.CustomVitals?.Current(index) ?? 0;
        var maximum = Player?.CustomVitals?.Maximum(index) ?? definition.Maximum;
        return Format("ui.hud.vital", "{0} {1}/{2}", Text(definition.Name), current, maximum);
    }

    private double VitalPercent(string key)
    {
        if (!TryVital(key, out var definition, out var index) || definition is null || Player?.CustomVitals is not { } pools)
        {
            return 0;
        }

        var maximum = pools.Maximum(index);
        if (maximum <= 0)
        {
            return 0;
        }

        return Percent(pools.Current(index), maximum);
    }

    private bool TryVital(string key, out VitalDefinition? definition, out int index)
    {
        var all = Content.Definitions.Vitals.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        for (var candidate = 0; candidate < count; candidate++)
        {
            if (string.Equals(all[candidate].Key, key, StringComparison.Ordinal))
            {
                definition = all[candidate];
                index = candidate;
                return true;
            }
        }

        definition = null;
        index = -1;
        return false;
    }

    private static bool TryParseVitalName(string name, string suffix, out string key)
    {
        const string Prefix = "vital.";
        if (name.StartsWith(Prefix, StringComparison.Ordinal)
            && name.EndsWith("." + suffix, StringComparison.Ordinal))
        {
            key = name[Prefix.Length..^(suffix.Length + 1)];
            if (key.Length is > 0 and <= 32)
            {
                return true;
            }
        }

        key = string.Empty;
        return false;
    }

}
