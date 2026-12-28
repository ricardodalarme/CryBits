namespace CryBits.Content.Pipeline.Folders;

/// <summary>The starter game written by <see cref="ProjectFolder.Create(string)"/>.</summary>
internal static class ProjectTemplate
{
    // A 32x32 red potion bottle.
    private const string PotionPng =
        "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAk0lEQVR42mNgGAVDDUxLsfmPD486gOYOOHHn9X98ePg7AJ8j6JYTRrYDBiwNIFtSMW0VVkwzhxCyGJdDBsRyqjoC3fL/W7bAMV0cAY9TDSMUy2EYJI4XU+IAZMvJdgAljhh0DkB3BFGWU9sBZOFRBwxZB1DFEdQsiAbEARQ5ghYV0oBYjrUhQsBiujVMBrRdOGwAAC749TV5s91EAAAAAElFTkSuQmCC";

    private const string Rules = /*lang=json,strict*/
        """
        {
          "fallbackLocale": "en",
          "tileSize": 32,
          "movement": {
            "walkUnitsPerTick": 64,
            "runUnitsPerTick": 128,
            "diagonalCostNumerator": 3,
            "diagonalCostDenominator": 2
          },
          "combat": {
            "baseDamage": 10,
            "defenseScale": 1,
            "criticalChancePerMille": 50,
            "criticalMultiplierPerMille": 1500,
            "attackWindUpTicks": 0,
            "attackHitTicks": 1,
            "attackRecoveryTicks": 22,
            "attackRangeTiles": 1
          },
          "vitals": {
            "regenIntervalTicks": 30,
            "hpPerRegen": 1,
            "mpPerRegen": 1
          },
          "progression": {
            "baseExperience": 100,
            "experienceGrowthPerMille": 150,
            "maxLevel": 99,
            "statPointsPerLevel": 3,
            "partySharePercent": 100
          },
          "loot": {
            "globalChanceMultiplierPerMille": 1000
          },
          "shops": {
            "buyMultiplierPerMille": 1000,
            "sellMultiplierPerMille": 500
          }
        }
        """;

    /// <summary>Writes a minimal valid project with no definitions or maps.</summary>
    /// <param name="root">The new project folder.</param>
    internal static void WriteEmpty(string root)
    {
        Text(root, "rules.json", Rules);
        Text(
            root,
            "assets.json",
            /*lang=json,strict*/
            """
            {
              "assets": []
            }
            """
        );
        Text(
            root,
            "localization/en.json",
            /*lang=json,strict*/
            """
            {
              "locale": "en",
              "entries": {}
            }
            """
        );
    }

    internal static void Write(string root)
    {
        Text(root, "rules.json", Rules);
        Text(
            root,
            "assets.json",
            /*lang=json,strict*/
            """
            {
              "assets": [
                {
                  "id": "0b6f6c1e-5a43-4f0e-9d0b-2f5c1a7e4b01",
                  "kind": "texture",
                  "path": "textures/health-potion.png"
                }
              ]
            }
            """
        );
        Text(
            root,
            "definitions/health-potion.json",
            /*lang=json,strict*/
            """
            {
              "items": [
                {
                  "id": "7c1a2d9e-3b84-4c55-8f16-9a0d4e2b6c02",
                  "name": "item.health-potion.name",
                  "description": "item.health-potion.description",
                  "icon": "0b6f6c1e-5a43-4f0e-9d0b-2f5c1a7e4b01",
                  "kind": "consumable",
                  "stackable": true,
                  "maxStack": 99,
                  "price": 25,
                  "potionExperience": 0,
                  "modifiers": [],
                  "effects": [
                    { "type": "heal", "amount": 30 }
                  ]
                }
              ]
            }
            """
        );
        Text(
            root,
            "localization/en.json",
            /*lang=json,strict*/
            """
            {
              "locale": "en",
              "entries": {
                "item.health-potion.description": "Restores 30 health.",
                "item.health-potion.name": "Health Potion"
              }
            }
            """
        );
        ProjectFolder.Write(
            Path.Combine(root, "assets", "textures", "health-potion.png"),
            Convert.FromBase64String(PotionPng)
        );
    }

    private static void Text(string root, string file, string content) =>
        ProjectFolder.Write(
            Path.Combine(root, file),
            System.Text.Encoding.UTF8.GetBytes(content.ReplaceLineEndings("\n") + "\n")
        );
}
