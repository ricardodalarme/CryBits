using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Core.Results;
using CryBits.Server.Admin.Roles;

namespace CryBits.Server.Admin;

/// <summary>
/// Builds the refusal errors of the administrative commands in words that say which right or rule was
/// missing, localized from the live content when it defines the keys.
/// </summary>
internal static class AdminRefusals
{
    /// <summary>The template used when a role lacks the right a command needs.</summary>
    public const string MissingRightKey = "admin.refused.missing_right";

    /// <summary>The template used when the account's assigned staff role no longer exists.</summary>
    public const string MissingRoleKey = "admin.refused.missing_role";

    /// <summary>The template used when the target holds an equal or higher role.</summary>
    public const string HigherRoleKey = "admin.refused.higher_role";

    /// <summary>The template used when the target is outside the role's allowed maps.</summary>
    public const string MapKey = "admin.refused.map";

    /// <summary>The template used when a role tries to grant a right it does not hold.</summary>
    public const string GrantRightKey = "admin.refused.grant_right";

    /// <summary>The template used when a ban is longer than the role allows.</summary>
    public const string BanLimitKey = "admin.refused.ban_limit";

    /// <summary>The refusal when the role cannot ban at all.</summary>
    public const string NoBanKey = "admin.refused.no_ban";

    /// <summary>The template used when a mute is longer than the role allows.</summary>
    public const string MuteLimitKey = "admin.refused.mute_limit";

    /// <summary>The refusal when the role cannot mute at all.</summary>
    public const string NoMuteKey = "admin.refused.no_mute";

    /// <summary>The refusal when a role cannot grant a role with stronger limits, maps or rules.</summary>
    public const string GrantRoleKey = "admin.refused.grant_role";

    private const string MissingRightFallback =
        "You are not allowed to run '{command}': your role lacks the '{right}' right.";
    private const string MissingRoleFallback =
        "You are not allowed to run '{command}': your staff role no longer exists. Ask the owner to assign another.";
    private const string HigherRoleFallback =
        "You are not allowed to run '{command}' on a player of an equal or higher role.";
    private const string MapFallback = "You cannot run '{command}' here: your role only acts on certain maps.";
    private const string GrantRightFallback =
        "You are not allowed to run '{command}': your role cannot grant the '{right}' right.";
    private const string BanLimitFallback = "Your role can ban for at most {hours} hours.";
    private const string NoBanFallback = "Your role cannot ban.";
    private const string MuteLimitFallback = "Your role can mute for at most {hours} hours.";
    private const string NoMuteFallback = "Your role cannot mute.";
    private const string GrantRoleFallback =
        "You are not allowed to run '{command}': your role cannot grant a role with stronger limits, maps or rules.";

    /// <summary>Creates the refusal that names the missing right.</summary>
    /// <param name="command">The refused command.</param>
    /// <param name="missing">The missing permission flags.</param>
    /// <param name="content">The live content used for localization, or <see langword="null"/>.</param>
    /// <returns>An unauthorized failure with the localized words.</returns>
    public static Error MissingRight(AdminCommand command, AdminPermission missing, ContentSnapshot? content)
    {
        var right = FirstFlag(missing);
        var template = Localize(content, MissingRightKey, MissingRightFallback);
        var word = LocalizeWord(content, right);
        return new Error(
            AdminErrors.Unauthorized,
            Replace(template, "{command}", command.Name).Replace("{right}", word, StringComparison.Ordinal)
        );
    }

    /// <summary>Creates the refusal that says the assigned role no longer exists.</summary>
    /// <param name="command">The refused command.</param>
    /// <param name="content">The live content used for localization, or <see langword="null"/>.</param>
    /// <returns>An unauthorized failure with the localized words.</returns>
    public static Error MissingRole(AdminCommand command, ContentSnapshot? content) =>
        new(
            AdminErrors.Unauthorized,
            Replace(Localize(content, MissingRoleKey, MissingRoleFallback), "{command}", command.Name)
        );

    /// <summary>Creates the refusal that says the target has an equal or higher role.</summary>
    /// <param name="command">The refused command.</param>
    /// <param name="content">The live content used for localization, or <see langword="null"/>.</param>
    /// <returns>An unauthorized failure with the localized words.</returns>
    public static Error HigherRole(AdminCommand command, ContentSnapshot? content) =>
        new(
            AdminErrors.Unauthorized,
            Replace(Localize(content, HigherRoleKey, HigherRoleFallback), "{command}", command.Name)
        );

    /// <summary>Creates the refusal that says the target is outside the role's maps.</summary>
    /// <param name="command">The refused command.</param>
    /// <param name="content">The live content used for localization, or <see langword="null"/>.</param>
    /// <returns>An unauthorized failure with the localized words.</returns>
    public static Error Map(AdminCommand command, ContentSnapshot? content) =>
        new(AdminErrors.Unauthorized, Replace(Localize(content, MapKey, MapFallback), "{command}", command.Name));

    /// <summary>Creates the refusal that says the role cannot grant a right it does not hold.</summary>
    /// <param name="command">The refused command.</param>
    /// <param name="right">The right that would be granted.</param>
    /// <param name="content">The live content used for localization, or <see langword="null"/>.</param>
    /// <returns>An unauthorized failure with the localized words.</returns>
    public static Error GrantRight(AdminCommand command, AdminPermission right, ContentSnapshot? content) =>
        new(
            AdminErrors.Unauthorized,
            Replace(Localize(content, GrantRightKey, GrantRightFallback), "{command}", command.Name)
                .Replace("{right}", LocalizeWord(content, FirstFlag(right)), StringComparison.Ordinal)
        );

    /// <summary>Creates the refusal that a ban is longer than the role allows.</summary>
    /// <param name="hours">The role's limit in hours.</param>
    /// <param name="content">The live content used for localization, or <see langword="null"/>.</param>
    /// <returns>A limit-exceeded failure with the localized words.</returns>
    public static Error BanLimit(int hours, ContentSnapshot? content) =>
        new(
            AdminErrors.LimitExceeded,
            Localize(content, BanLimitKey, BanLimitFallback)
                .Replace(
                    "{hours}",
                    hours.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    StringComparison.Ordinal
                )
        );

    /// <summary>Creates the refusal that the role cannot ban.</summary>
    /// <param name="content">The live content used for localization, or <see langword="null"/>.</param>
    /// <returns>A limit-exceeded failure with the localized words.</returns>
    public static Error NoBan(ContentSnapshot? content) =>
        new(AdminErrors.LimitExceeded, Localize(content, NoBanKey, NoBanFallback));

    /// <summary>Creates the refusal that a role cannot grant a role with stronger limits, maps or rules.</summary>
    /// <param name="command">The refused command.</param>
    /// <param name="content">The live content used for localization, or <see langword="null"/>.</param>
    /// <returns>An unauthorized failure with the localized words.</returns>
    public static Error GrantRole(AdminCommand command, ContentSnapshot? content) =>
        new(
            AdminErrors.Unauthorized,
            Replace(Localize(content, GrantRoleKey, GrantRoleFallback), "{command}", command.Name)
        );

    /// <summary>Creates the refusal that a mute is longer than the role allows.</summary>
    /// <param name="hours">The role's limit in hours.</param>
    /// <param name="content">The live content used for localization, or <see langword="null"/>.</param>
    /// <returns>A limit-exceeded failure with the localized words.</returns>
    public static Error MuteLimit(int hours, ContentSnapshot? content) =>
        new(
            AdminErrors.LimitExceeded,
            Localize(content, MuteLimitKey, MuteLimitFallback)
                .Replace(
                    "{hours}",
                    hours.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    StringComparison.Ordinal
                )
        );

    /// <summary>Creates the refusal that the role cannot mute.</summary>
    /// <param name="content">The live content used for localization, or <see langword="null"/>.</param>
    /// <returns>A limit-exceeded failure with the localized words.</returns>
    public static Error NoMute(ContentSnapshot? content) =>
        new(AdminErrors.LimitExceeded, Localize(content, NoMuteKey, NoMuteFallback));

    /// <summary>The localization key of a right's display words.</summary>
    /// <param name="right">The right.</param>
    /// <returns>The localization key, such as <c>admin.right.mute</c>.</returns>
    public static LocalizationKey RightNameKey(AdminPermission right) => new("admin.right." + KeyOf(FirstFlag(right)));

    private static AdminPermission FirstFlag(AdminPermission permission)
    {
        if (permission == AdminPermission.None)
        {
            return AdminPermission.None;
        }

        foreach (var flag in AllFlags)
        {
            if ((permission & flag) != 0)
            {
                return flag;
            }
        }

        return permission;
    }

    private static readonly AdminPermission[] AllFlags =
    [
        AdminPermission.ReadStatus,
        AdminPermission.Kick,
        AdminPermission.Ban,
        AdminPermission.Mute,
        AdminPermission.Teleport,
        AdminPermission.Announce,
        AdminPermission.SaveAll,
        AdminPermission.ReloadContent,
        AdminPermission.ResetAccount,
        AdminPermission.Development,
        AdminPermission.ReadReports,
        AdminPermission.AssignRoles,
    ];

    private static string KeyOf(AdminPermission right) =>
        right switch
        {
            AdminPermission.ReadStatus => "read_status",
            AdminPermission.Kick => "kick",
            AdminPermission.Ban => "ban",
            AdminPermission.Mute => "mute",
            AdminPermission.Teleport => "teleport",
            AdminPermission.Announce => "announce",
            AdminPermission.SaveAll => "save_all",
            AdminPermission.ReloadContent => "reload_content",
            AdminPermission.ResetAccount => "reset_account",
            AdminPermission.Development => "development",
            AdminPermission.ReadReports => "read_reports",
            AdminPermission.AssignRoles => "assign_roles",
            _ => "unknown",
        };

    private static string LocalizeWord(ContentSnapshot? content, AdminPermission right)
    {
        var fallback = right switch
        {
            AdminPermission.ReadStatus => "read status",
            AdminPermission.Kick => "kick",
            AdminPermission.Ban => "ban",
            AdminPermission.Mute => "mute",
            AdminPermission.Teleport => "teleport",
            AdminPermission.Announce => "announce",
            AdminPermission.SaveAll => "save all",
            AdminPermission.ReloadContent => "reload content",
            AdminPermission.ResetAccount => "reset account",
            AdminPermission.Development => "development",
            AdminPermission.ReadReports => "see reports",
            AdminPermission.AssignRoles => "assign roles",
            _ => "unknown",
        };
        return Localize(content, RightNameKey(right).Value, fallback);
    }

    /// <summary>Looks up one localized administrative text, with an English fallback when content misses it.</summary>
    /// <param name="content">The live content, or <see langword="null"/>.</param>
    /// <param name="key">The localization key.</param>
    /// <param name="fallback">The English text used when no catalog defines the key.</param>
    /// <returns>The localized text, or <paramref name="fallback"/>.</returns>
    public static string Localized(ContentSnapshot? content, string key, string fallback) =>
        Localize(content, key, fallback);

    private static string Localize(ContentSnapshot? content, string key, string fallback) =>
        content is not null
        && content.Localization.TryGet(new LocalizationKey(key), out var text)
        && !string.IsNullOrWhiteSpace(text)
            ? text
            : fallback;

    private static string Replace(string template, string token, string value) =>
        template.Replace(token, value, StringComparison.Ordinal);
}
