using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>A weapon's attack is created, changed and removed in the form and survives reopening.</summary>
public sealed class WeaponFormTests
{
    [Fact]
    public void A_weapon_attack_survives_saving_and_reopening()
    {
        var game = StarterGameCopy.Create();
        try
        {
            var sword = EditorProjects
                .Open(game)
                .Snapshot.Definitions.Items.Items.First(static item =>
                    item.EquipSlot == EquipmentSlot.Weapon && item.Weapon is null
                );

            var made = Edit(game, sword.Id, static form =>
            {
                form.SetValue("Weapon", true);
                form.SetValue("Weapon.Shape", WeaponShape.Projectile);
                form.SetValue("Weapon.RangeTiles", 5);
            });
            Assert.Equal(WeaponShape.Projectile, made.Weapon!.Shape);
            Assert.Equal(5, made.Weapon.RangeTiles);
            Assert.True(made.Weapon.ProjectileSpeed > 0);

            var changed = Edit(game, sword.Id, static form =>
            {
                form.SetValue("Weapon.Shape", WeaponShape.Line);
                form.SetValue("Weapon.WindUpTicks", 3);
                form.SetValue("Weapon.HitTicks", 1);
                form.SetValue("Weapon.RecoveryTicks", 8);
            });
            Assert.Equal(
                made.Weapon with
                {
                    Shape = WeaponShape.Line,
                    WindUpTicks = 3,
                    HitTicks = 1,
                    RecoveryTicks = 8,
                    ProjectileSpeed = 0,
                },
                changed.Weapon
            );

            var removed = Edit(game, sword.Id, static form => form.SetValue("Weapon", false));
            Assert.Null(removed.Weapon);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    private static ItemDefinition Edit(string game, ContentId<ItemDefinition> id, Action<DefinitionForm> change)
    {
        var folder = EditorProjects.Open(game);
        using var session = new ProjectSession(
            folder.Snapshot,
            new FakeContentStore { BaseSnapshot = folder.Snapshot }
        );
        var form = new DefinitionForm(typeof(ItemDefinition), DefinitionFormRegistry.Default, session);
        form.LoadExisting(folder.Snapshot.Definitions.Items.Get(id));
        change(form);
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        folder.Save(draft);
        return EditorProjects.Open(game).Snapshot.Definitions.Items.Get(id);
    }
}
