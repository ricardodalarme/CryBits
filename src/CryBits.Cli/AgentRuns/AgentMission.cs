namespace CryBits.Cli.AgentRuns;

/// <summary>Time, cost and step limits enforced for one agent test mission (E17-08).</summary>
/// <param name="TimeLimit">Maximum wall-clock duration for the mission.</param>
/// <param name="MaxCostUsd">Maximum model/API spend allowed for the mission in USD.</param>
/// <param name="MaxSteps">Maximum number of tool actions allowed in the mission.</param>
public sealed record AgentMissionBudget(TimeSpan TimeLimit, decimal MaxCostUsd, int MaxSteps)
{
    /// <summary>Validates that every limit is positive or zero for cost.</summary>
    public void Validate()
    {
        if (TimeLimit <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(TimeLimit), "Time limit must be positive.");
        }

        if (MaxCostUsd < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxCostUsd), "Cost limit cannot be negative.");
        }

        if (MaxSteps <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxSteps), "Max steps must be positive.");
        }
    }
}

/// <summary>One exploratory testing mission run by an agent against a CryBits game.</summary>
/// <param name="Id">Stable slug used on the CLI and in reports.</param>
/// <param name="Name">Human-readable mission name.</param>
/// <param name="Description">What this persona tries to break or verify.</param>
/// <param name="Prompt">Instructions handed to an LLM agent when running this mission interactively.</param>
/// <param name="Budget">Default time, cost and step caps.</param>
/// <param name="Tags">Classification tags for filtering and reporting.</param>
public sealed record AgentMission(
    string Id,
    string Name,
    string Description,
    string Prompt,
    AgentMissionBudget Budget,
    IReadOnlyList<string> Tags
);

/// <summary>The five standard CryBits exploratory agent testing missions (E17-08).</summary>
public static class AgentMissionCatalog
{
    /// <summary>All built-in missions in standard run order.</summary>
    public static IReadOnlyList<AgentMission> All { get; } =
    [
        new(
            Id: "new-game-maker",
            Name: "New game maker",
            Description: "Opens a copy of the project, adds content, validates and builds it the way a first-time game maker does.",
            Prompt: "Copy the sample project, open it with the Make tools, create a new map and a new item, check for validation errors, and build the game bundle. Report any confusing error, failed validation on valid content, or build failure.",
            Budget: new AgentMissionBudget(TimeSpan.FromMinutes(3), 0.75m, 40),
            Tags: ["authoring", "content", "build"]
        ),
        new(
            Id: "new-player",
            Name: "New player",
            Description: "Enters the sample game as a fresh character, explores, talks to NPCs, fights monsters and loots drops.",
            Prompt: "Start the sample game with one player, observe the starting village, walk around, talk to nearby NPCs, fight a monster, and pick up any drop. Report any crash, stuck state, invalid health, or missing observation.",
            Budget: new AgentMissionBudget(TimeSpan.FromMinutes(4), 1.00m, 60),
            Tags: ["gameplay", "movement", "combat"]
        ),
        new(
            Id: "trader",
            Name: "Trader",
            Description: "Tests NPC shops and two-player trades for gold/item conservation and clean error handling.",
            Prompt: "Start the sample game with two players, visit the village trader to buy and sell items, and exercise player-to-player trading. Report any item duplication, negative gold, or stuck trade state.",
            Budget: new AgentMissionBudget(TimeSpan.FromMinutes(4), 1.00m, 60),
            Tags: ["gameplay", "economy", "trade"]
        ),
        new(
            Id: "cheater",
            Name: "Cheater",
            Description: "Sends out-of-range, negative, malformed and rapid hostile actions to verify server authority.",
            Prompt: "Start the sample game and try invalid or hostile actions: buying zero or negative quantities, dropping invalid slots, attacking out of range, and repeating conflicting actions rapidly. Report any crash, unearned item/gold, or unhandled server error.",
            Budget: new AgentMissionBudget(TimeSpan.FromMinutes(3), 0.75m, 50),
            Tags: ["security", "authority", "hostile"]
        ),
        new(
            Id: "button-masher",
            Name: "Someone who presses everything",
            Description: "Rapidly alternates movement, attacks, pickups, drops, chat and ticks to shake out races and crashes.",
            Prompt: "Start the sample game with two players and rapidly interleave movement in every direction, attacks, pickups, drops, chat messages and tick steps. Report any crash, disconnect, or broken state.",
            Budget: new AgentMissionBudget(TimeSpan.FromMinutes(3), 0.75m, 80),
            Tags: ["stress", "gameplay", "fuzz"]
        ),
    ];

    /// <summary>Finds one mission by its slug, or returns <see langword="null"/> when unknown.</summary>
    /// <param name="id">The mission slug.</param>
    public static AgentMission? Find(string id) =>
        All.FirstOrDefault(mission => string.Equals(mission.Id, id, StringComparison.OrdinalIgnoreCase));
}
