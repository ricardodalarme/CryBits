using Foundation;
using UIKit;

namespace CryBits.Client.iOS;

/// <summary>The app; <see cref="GameScene"/> starts the game.</summary>
[Register("AppDelegate")]
public sealed class Program : UIApplicationDelegate
{
    private static void Main(string[] args) => UIApplication.Main(args, null, typeof(Program));
}
