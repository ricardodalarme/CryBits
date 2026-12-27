using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace CryBits.Content.Definitions;

/// <summary>Who hears a chat channel.</summary>
public enum ChatRange
{
    /// <summary>Players near the writer.</summary>
    Near = 0,

    /// <summary>Everyone on the writer's map.</summary>
    Map = 1,

    /// <summary>Everyone on the server.</summary>
    Server = 2,

    /// <summary>The writer's party.</summary>
    Party = 3,

    /// <summary>The two players of a trade.</summary>
    Trade = 4,
}

/// <summary>
/// One chat channel of a game, written with <c>/command text</c> or from its tab. A game that defines none has
/// the built-in ones: say, global, party and trade.
/// </summary>
[Definition("chat_channel", List = "chatChannels", Title = "Chat channels")]
public sealed record ChatChannelDefinition : Definition<ChatChannelDefinition>
{
    /// <summary>The most letters a command word has.</summary>
    public const int MaxCommandLength = 16;

    private readonly ImmutableArray<Condition> _conditions = [];

    /// <summary>The word typed after <c>/</c>.</summary>
    [Description("The word players type after / to write here, such as g. Lower case letters and digits.")]
    [StringLength(MaxCommandLength)]
    public string Command { get; init; } = string.Empty;

    /// <summary>Who hears it.</summary>
    [Description("Who hears a line written here.")]
    public ChatRange Range { get; init; }

    /// <summary>The colour of its lines.</summary>
    [Description("The colour of its lines in the chat box. Its name is shown too.")]
    public LookTint Color { get; init; } = LookTint.White;

    /// <summary>What must hold to write here.</summary>
    [Form("Can be written only when", "Every condition must hold to write here, such as a level for new characters.")]
    public ImmutableArray<Condition> Conditions
    {
        get => _conditions;
        init => _conditions = ContentArrays.Normalize(value);
    }

    /// <summary>The seconds between two lines of one player.</summary>
    [DisplayName("Seconds between lines")]
    [Description("How long a player waits before writing here again. Zero for no wait.")]
    [Range(0, 3600)]
    public int WaitSeconds { get; init; }

    /// <summary>Whether players cannot write here.</summary>
    [DisplayName("Read only")]
    [Description("Players only read this channel.")]
    public bool ReadOnly { get; init; }

    /// <summary>Whether lines may hold web addresses.</summary>
    [DisplayName("Allow web addresses")]
    [Description("Lets players write web addresses here. Off keeps advertisements out.")]
    public bool AllowWebAddresses { get; init; }

    /// <summary>The channels of a game that defines none.</summary>
    public static ImmutableArray<ChatChannelDefinition> BuiltIn { get; } =
    [
        Fixed(1, "say", "ui.chat.channel.say", ChatRange.Near, LookTint.White),
        Fixed(2, "g", "ui.chat.channel.global", ChatRange.Server, new LookTint(255, 200, 90, 255)),
        Fixed(3, "p", "ui.chat.channel.party", ChatRange.Party, new LookTint(120, 200, 255, 255)),
        Fixed(4, "t", "ui.chat.channel.trade", ChatRange.Trade, new LookTint(150, 230, 140, 255)),
    ];

    /// <summary>The channels of a game, in the order of its content.</summary>
    /// <param name="content">The loaded content.</param>
    public static ImmutableArray<ChatChannelDefinition> Of(ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var defined = content.Definitions.Get<ChatChannelDefinition>().All;
        return defined.IsEmpty ? BuiltIn : [.. defined];
    }

    /// <summary>The channel a line without a command goes to: the first nearby one that can be written.</summary>
    /// <param name="content">The loaded content.</param>
    public static ChatChannelDefinition? Default(ContentSnapshot content)
    {
        var channels = Of(content);
        return channels.FirstOrDefault(static c => c is { Range: ChatRange.Near, ReadOnly: false })
            ?? channels.FirstOrDefault(static c => !c.ReadOnly);
    }

    private static ChatChannelDefinition Fixed(int number, string command, string name, ChatRange range, LookTint color) =>
        new()
        {
            Id = new ContentId<ChatChannelDefinition>(new Guid(0x63686174, 0, 0x4000, 0x80, 0, 0, 0, 0, 0, 0, (byte)number)),
            Name = new LocalizationKey(name),
            Command = command,
            Range = range,
            Color = color,
        };
}
