using System.Collections.Immutable;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>The administrative rights a staff role holds, one flag at a time.</summary>
[Flags]
public enum StaffRight
{
    /// <summary>No right.</summary>
    None = 0,

    /// <summary>Read the server status and the session list.</summary>
    ReadStatus = 1,

    /// <summary>Disconnect a player.</summary>
    Kick = 2,

    /// <summary>Ban or unban a player or address, up to the role's limit.</summary>
    Ban = 4,

    /// <summary>Mute or unmute a player, up to the role's limit.</summary>
    Mute = 8,

    /// <summary>Move a player within or across zones.</summary>
    Teleport = 16,

    /// <summary>Send a server announcement to every player.</summary>
    Announce = 32,

    /// <summary>Flush every active character save.</summary>
    SaveAll = 64,

    /// <summary>Reload the live content bundle.</summary>
    ReloadContent = 128,

    /// <summary>Issue an account password reset token.</summary>
    ResetAccount = 256,

    /// <summary>Pause, step and seed a development server.</summary>
    Development = 512,

    /// <summary>Read the reports players have sent.</summary>
    ReadReports = 1024,

    /// <summary>Assign and revoke the staff roles of accounts.</summary>
    AssignRoles = 2048,
}

/// <summary>
/// One role the owner gives to a member of staff: its look, the rights it holds one by one, and the limits
/// and rules that apply while the role runs a command.
/// </summary>
/// <remarks>
/// A game defines the roles it wants. Leaving the list empty keeps the engine's built-in levels from the
/// account access value, so a game never has to define roles it does not use.
/// </remarks>
[FormType(
    TextKey = "staff_role",
    NameHelp = "The role's name, shown in the editor and to staff.",
    DescriptionHelp = "A short note about what this role is for.",
    Groups = ["General", "Look", "Rights", "Limits", "Rules"]
)]
[Definition("staff_role", List = "staffRoles", Title = "Staff roles")]
public sealed record StaffRoleDefinition : Definition<StaffRoleDefinition>
{
    /// <summary>The longest mark drawn before a name.</summary>
    public const int MaxMarkLength = 8;

    /// <summary>The largest number of hours a ban may last under this role.</summary>
    public const int MaxBanHoursLimit = 24 * 365;

    /// <summary>The largest number of hours a mute may last under this role.</summary>
    public const int MaxMuteHoursLimit = 24 * 365;

    /// <summary>The mark shown before the name of a character with this role, such as <c>[Helper]</c> or <c>*</c>.</summary>
    [Form("Mark", "Shown before the name of a character with this role. Leave empty for no mark.", Group = "Look")]
    [StringLength(MaxMarkLength)]
    public string Mark { get; init; } = string.Empty;

    /// <summary>The colour of the name of a character with this role.</summary>
    [Form("Name colour", "The colour of the character's name while this role is active.", Group = "Look")]
    public LookTint Color { get; init; } = LookTint.White;

    /// <summary>The rights this role holds, one by one.</summary>
    [Form(
        "Rights",
        "Each command this role may run. A command whose right is not checked refuses with the missing right.",
        Group = "Rights"
    )]
    public StaffRight Rights { get; init; } = StaffRight.None;

    /// <summary>The longest ban this role may issue, in hours; zero means the role cannot ban.</summary>
    [DisplayName("Longest ban (hours)")]
    [Description("How long a ban this role issues may last. 0 means the role cannot ban.")]
    [Range(0, MaxBanHoursLimit)]
    [Form(Group = "Limits")]
    public int MaxBanHours { get; init; } = 72;

    /// <summary>The longest mute this role may issue, in hours; zero means the role cannot mute.</summary>
    [DisplayName("Longest mute (hours)")]
    [Description("How long a mute this role issues may last. 0 means the role cannot mute.")]
    [Range(0, MaxMuteHoursLimit)]
    [Form(Group = "Limits")]
    public int MaxMuteHours { get; init; } = 24;

    /// <summary>The maps the role may act on; empty means every map.</summary>
    [DisplayName("Only on these maps")]
    [Description(
        "Leave empty to allow the role everywhere. With maps chosen, commands on a character elsewhere are refused."
    )]
    [Form(Group = "Rules", Each = "Map")]
    public ImmutableArray<MapId> AllowedMaps
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>Whether the strongest actions need a second member of staff to confirm them.</summary>
    [DisplayName("Two staff for strong actions")]
    [Description("When on, a ban, account reset or content reload needs another member of staff to approve it.")]
    [Form(Group = "Rules")]
    public bool NeedsSecondStaff { get; init; }

    /// <summary>Whether a character with this role must take an extra login step.</summary>
    [DisplayName("Extra login step")]
    [Description("When on, a character with this role must confirm again after choosing it.")]
    [Form(Group = "Rules")]
    public bool ExtraLoginStep { get; init; }

    /// <summary>Whether a character with this role cannot trade or drop items to players.</summary>
    [DisplayName("Cannot trade or drop to players")]
    [Description("When on, the character cannot open trades or drop items where players can take them.")]
    [Form(Group = "Rules")]
    public bool CannotTradeOrDrop { get; init; }

    /// <summary>Whether a character with this role stays out of rankings.</summary>
    [DisplayName("Not in rankings")]
    [Description("When on, the character's values are left out of leaderboards.")]
    [Form(Group = "Rules")]
    public bool HiddenFromRankings { get; init; }
}
