using CryBits.Client.Modules;

namespace CryBits.Client.Social;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class SocialClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) => client.AddState(context => new PlayerNames(context));
}
