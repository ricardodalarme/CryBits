using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>How one tab of a bank is shown.</summary>
/// <param name="Name">The tab's name.</param>
/// <param name="Icon">The tab's picture.</param>
public sealed record BankTabLook(
    [property: Form("Name", "What the tab is called.")] LocalizationKey Name,
    [property: Form("Picture", "A small picture beside the name.", Asset = AssetFamily.Image)] AssetId Icon
);
