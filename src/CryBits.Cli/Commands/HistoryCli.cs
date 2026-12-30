using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.History;
using CryBits.Persistence.Records;
using CryBits.Server.Zones;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Options shared by <c>history</c> subcommands.</summary>
public class HistoryConnectionSettings : LocalCommandSettings
{
    /// <summary>The database connection string.</summary>
    [CommandOption("--database <CONNECTION>")]
    public string Database { get; set; } = "Data Source=crybits.db";

    /// <summary>The database provider: <c>sqlite</c> or <c>postgres</c>, or empty to infer it.</summary>
    [CommandOption("--provider <PROVIDER>")]
    public string? Provider { get; set; }
}

/// <summary>Options of <c>history give</c> and <c>history take</c>.</summary>
public class HistoryItemSettings : HistoryConnectionSettings
{
    /// <summary>The character identity or display name.</summary>
    [CommandArgument(0, "<character>")]
    public string Character { get; set; } = string.Empty;

    /// <summary>The item definition identity.</summary>
    [CommandArgument(1, "<item>")]
    public string Item { get; set; } = string.Empty;

    /// <summary>The positive amount to give or take.</summary>
    [CommandArgument(2, "<amount>")]
    public int Amount { get; set; }

    /// <summary>Whether the item is the game's currency.</summary>
    [CommandOption("--money")]
    public bool Money { get; set; }

    /// <summary>Who requested the repair, for the audit row.</summary>
    [CommandOption("--requester <NAME>")]
    public string Requester { get; set; } = "cli";
}

internal static class HistoryCli
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    public static bool TryProvider(
        HistoryConnectionSettings settings,
        out PersistenceProvider provider,
        out string error
    )
    {
        if (!BackupCommand.TryResolveProvider(settings.Provider, settings.Database, out provider, out error))
        {
            return false;
        }

        return true;
    }

    public static bool TryDay(string? value, out DateOnly day, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            day = DateOnly.FromDateTime(TimeProvider.System.GetUtcNow().UtcDateTime);
            return true;
        }

        if (DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
        {
            return true;
        }

        error = $"--date '{value}' is not a yyyy-MM-dd day.";
        return false;
    }

    public static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    public static string Row(ItemHistoryRecord row, IReadOnlyDictionary<Guid, string>? names = null)
    {
        var character = NameOrId(names, row.CharacterId);
        var other = row.OtherCharacterId is { } value ? $" other {NameOrId(names, value)}" : string.Empty;
        var money = row.IsMoney ? " money" : string.Empty;
        var trade = row.Reference > 0 ? $" trade {row.Reference}" : string.Empty;
        return FormattableString.Invariant(
            $"#{row.Tick} {row.OccurredAt:u} trace {row.TraceId:D} entry {row.Id:D} {row.Kind}/{row.Reason} char {character}{other} item {row.ItemId:D} x{row.Amount} before {row.Before} after {row.After}{money}{trade}"
        );
    }

    private static string NameOrId(IReadOnlyDictionary<Guid, string>? names, Guid id) =>
        names is not null && names.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : id.ToString("D", CultureInfo.InvariantCulture);

    private static bool TryStackLimit(string? game, Guid itemId, out int maxStack, out string error)
    {
        maxStack = 0;
        if (string.IsNullOrWhiteSpace(game))
        {
            error = "Give --game <folder of the built game>, so the item can be checked.";
            return false;
        }

        try
        {
            var folder = File.Exists(game) ? Path.GetDirectoryName(Path.GetFullPath(game))! : game;
            var content = GameContent.Load(game, ModuleFolder.LoadContent(folder, new RpgShared()).Effects);
            if (!content.Definitions.Items.TryGet(new ContentId<ItemDefinition>(itemId), out var item))
            {
                error = $"The game has no item {itemId:D}.";
                return false;
            }

            maxStack = item.Stackable ? item.MaxStack : 1;
            error = string.Empty;
            return true;
        }
        catch (Exception exception)
            when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            error = exception.Message;
            return false;
        }
    }

    public static async Task<int> RunItemRepairAsync(
        IAnsiConsole console,
        HistoryItemSettings settings,
        bool give,
        CancellationToken ct
    )
    {
        if (!TryProvider(settings, out var provider, out var error))
        {
            console.WriteLine("error[history.invalid_request]: " + error);
            return 1;
        }

        if (!Guid.TryParse(settings.Item, out var itemId) || itemId == Guid.Empty)
        {
            console.WriteLine("error[history.invalid_request]: Give the item definition identity as a GUID.");
            return 1;
        }

        var maxStack = 0;
        if (give && !TryStackLimit(((HistoryGiveSettings)settings).Game, itemId, out maxStack, out error))
        {
            console.WriteLine("error[history.invalid_request]: " + error);
            return 1;
        }

        var result = give
            ? await HistoryWriter
                .GiveAsync(
                    settings.Database,
                    provider,
                    settings.Character,
                    itemId,
                    settings.Amount,
                    settings.Money,
                    settings.Requester,
                    maxStack,
                    cancellationToken: ct
                )
                .ConfigureAwait(false)
            : await HistoryWriter
                .TakeAsync(
                    settings.Database,
                    provider,
                    settings.Character,
                    itemId,
                    settings.Amount,
                    settings.Money,
                    settings.Requester,
                    cancellationToken: ct
                )
                .ConfigureAwait(false);
        if (result.IsFailure)
        {
            console.WriteLine($"error[{result.Error.Code}]: {result.Error.Message}");
            return 1;
        }

        if (settings.Json)
        {
            console.WriteLine(Json(result.Value));
            return 0;
        }

        var value = result.Value;
        console.WriteLine(
            $"{(give ? "gave" : "took")} {value.Amount.ToString(CultureInfo.InvariantCulture)} of {value.ItemId:D} "
                + $"{(give ? "to" : "from")} {value.CharacterName} ({value.CharacterId:D}); balance {value.Before.ToString(CultureInfo.InvariantCulture)} -> {value.After.ToString(CultureInfo.InvariantCulture)}"
        );
        return 0;
    }
}
