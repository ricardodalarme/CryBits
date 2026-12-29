using CryBits.Content.Definitions.Shops;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for shop definitions.</summary>
internal static class ShopValidationRules
{
    internal static void ValidateShop(ValidationContext context, ShopDefinition definition)
    {
        var source = ValidationSources.Definition("shop", definition.Id.Value);

        GameTuningValidationRules.Check(
            context,
            definition.OpenHour is >= 0 and <= 23 && definition.CloseHour is >= 0 and <= 23,
            source,
            "openHour and closeHour must be 0 to 23"
        );

        foreach (var entry in definition.Items)
        {
            if (entry.BuyPrice < 0 || entry.SellPrice < 0)
            {
                context.Error(
                    ValidationCodes.InvalidShopPrice,
                    FormattableString.Invariant(
                        $"The shop prices for '{entry.Item.Value:D}' must not be negative, but buy is {entry.BuyPrice} and sell is {entry.SellPrice}."
                    ),
                    source
                );
                continue;
            }

            if (entry.SellPrice > entry.BuyPrice)
            {
                context.Error(
                    ValidationCodes.InvalidShopPrice,
                    FormattableString.Invariant(
                        $"The sell price {entry.SellPrice} of '{entry.Item.Value:D}' exceeds the buy price {entry.BuyPrice}."
                    ),
                    source
                );
            }
        }
    }
}
