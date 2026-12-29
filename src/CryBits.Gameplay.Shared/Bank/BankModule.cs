using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Bank;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class BankModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<BankSession>()
            .AddCommand<MoveBankItem>()
            .AddCommand<MoveBankMoney>()
            .AddCommand<ViewBank>()
            .AddCommand<SortBank>()
            .AddCommand<BuyBankTab>()
            .AddCommand<CloseBank>()
            .AddEvent<BankShownEvent>()
            .AddEvent<BankClosedEvent>();
    }
}
