using CryBits.Content.Definitions;

namespace CryBits.Content.Rules;

/// <summary>What a game chooses about one of the chat channels.</summary>
/// <param name="Color">The colour of its lines.</param>
/// <param name="WaitSeconds">The seconds a player waits before writing there again; zero for no wait.</param>
/// <param name="AllowWebAddresses">Whether lines may hold web addresses.</param>
/// <param name="MinLevel">The level a character needs to write there; zero for none.</param>
public sealed record ChatChannelRules(LookTint Color, int WaitSeconds, bool AllowWebAddresses, int MinLevel)
{
    /// <summary>The longest wait between two lines.</summary>
    public const int MaxWaitSeconds = 3600;

    /// <summary>Whether every number is in range.</summary>
    public bool IsValid => WaitSeconds is >= 0 and <= MaxWaitSeconds && MinLevel >= 0;
}

/// <summary>The chat channels of a game: say (<c>/say</c>), global (<c>/g</c>), party (<c>/p</c>) and trade (<c>/t</c>).</summary>
/// <param name="Say">Players near the writer.</param>
/// <param name="Global">Everyone on the server.</param>
/// <param name="Party">The writer's party.</param>
/// <param name="Trade">The two players of a trade.</param>
public sealed record ChatRules(
    ChatChannelRules Say,
    ChatChannelRules Global,
    ChatChannelRules Party,
    ChatChannelRules Trade
)
{
    /// <summary>The settings of a game that chooses none.</summary>
    public static ChatRules Default { get; } =
        new(
            Plain(LookTint.White),
            Plain(new LookTint(255, 200, 90)),
            Plain(new LookTint(120, 200, 255)),
            Plain(new LookTint(150, 230, 140))
        );

    /// <summary>Whether every channel is valid.</summary>
    public bool IsValid =>
        Say?.IsValid == true && Global?.IsValid == true && Party?.IsValid == true && Trade?.IsValid == true;

    private static ChatChannelRules Plain(LookTint color) => new(color, 0, false, 0);
}
