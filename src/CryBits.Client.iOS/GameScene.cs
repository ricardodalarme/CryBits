using CryBits.Client.Game;
using CryBits.Client.Startup;
using Foundation;
using UIKit;

namespace CryBits.Client.iOS;

/// <summary>
/// The app's one scene: copies the packaged game to where it can be written beside, and starts it. iOS 27
/// shows nothing without a scene, and MonoGame makes its window without one.
/// </summary>
[Register("GameScene")]
public sealed class GameScene : UIResponder, IUIWindowSceneDelegate
{
    private Microsoft.Xna.Framework.Game? _game;

    /// <summary>Starts the game in the scene.</summary>
    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (_game is not null || scene is not UIWindowScene windowScene)
        {
            return;
        }

        var packaged = Path.Combine(NSBundle.MainBundle.BundlePath, "game");
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "game");
        Directory.CreateDirectory(folder);
        foreach (var name in (string[])["content.cbz", PackagedGame.ConnectionFileName])
        {
            File.Copy(Path.Combine(packaged, name), Path.Combine(folder, name), overwrite: true);
        }

        _game = ClientProgram.Create(PackagedGame.Open(folder), Options(), new PhoneWindow());
        _game.Run();
        var controller = (UIViewController)_game.Services.GetService(typeof(UIViewController))!;
        var window = controller.View!.Window!;
        window.WindowScene = windowScene;
        window.MakeKeyAndVisible();
    }

    // A Debug build takes an account from the environment, so a tool can play without a keyboard.
    private static PlayOptions Options() =>
#if DEBUG
        new()
        {
            User = Environment.GetEnvironmentVariable("CRYBITS_USER"),
            Password = Environment.GetEnvironmentVariable("CRYBITS_PASSWORD"),
            Character = Environment.GetEnvironmentVariable("CRYBITS_CHARACTER"),
        };
#else
        new();
#endif
}
