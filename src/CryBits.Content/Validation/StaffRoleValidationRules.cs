using CryBits.Content.Definitions;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for staff role definitions.</summary>
internal static class StaffRoleValidationRules
{
    internal static void ValidateStaffRoles(ValidationContext context)
    {
        foreach (var definition in context.Definitions.StaffRoles.All)
        {
            var at = ValidationSources.Definition("staff role", definition.Id.Value);
            void Fail(string message) => context.Error(ValidationCodes.InvalidDefinition, message, at);

            if (definition.Mark.Length > StaffRoleDefinition.MaxMarkLength)
            {
                Fail(
                    FormattableString.Invariant(
                        $"The mark must be at most {StaffRoleDefinition.MaxMarkLength} characters."
                    )
                );
            }

            if (definition.MaxBanHours is < 0 or > StaffRoleDefinition.MaxBanHoursLimit)
            {
                Fail(
                    FormattableString.Invariant(
                        $"Longest ban must be 0 to {StaffRoleDefinition.MaxBanHoursLimit} hours."
                    )
                );
            }

            if (definition.MaxMuteHours is < 0 or > StaffRoleDefinition.MaxMuteHoursLimit)
            {
                Fail(
                    FormattableString.Invariant(
                        $"Longest mute must be 0 to {StaffRoleDefinition.MaxMuteHoursLimit} hours."
                    )
                );
            }

            var rights = (int)definition.Rights;
            var known = (int)(
                StaffRight.ReadStatus
                | StaffRight.Kick
                | StaffRight.Ban
                | StaffRight.Mute
                | StaffRight.Teleport
                | StaffRight.Announce
                | StaffRight.SaveAll
                | StaffRight.ReloadContent
                | StaffRight.ResetAccount
                | StaffRight.Development
                | StaffRight.ReadReports
                | StaffRight.AssignRoles
            );
            if ((rights & ~known) != 0)
            {
                Fail("The rights carry a value the staff right list does not define; remove it.");
            }
        }
    }
}
