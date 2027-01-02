using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using CryBits.Client.Game;
using CryBits.Client.Startup;
using Microsoft.Xna.Framework;

namespace CryBits.Client.Android;

/// <summary>Copies the packaged game to where it can be read as files, and starts it.</summary>
[Activity(
    Name = "net.crybits.client.MainActivity",
    MainLauncher = true,
    ScreenOrientation = ScreenOrientation.SensorLandscape,
    ConfigurationChanges = ConfigChanges.Orientation
        | ConfigChanges.ScreenSize
        | ConfigChanges.Keyboard
        | ConfigChanges.KeyboardHidden
        | ConfigChanges.ScreenLayout
)]
public sealed class MainActivity : AndroidGameActivity
{
    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var folder = Path.Combine(FilesDir!.AbsolutePath, "game");
        Directory.CreateDirectory(folder);
        foreach (var name in (string[])["content.cbz", PackagedGame.ConnectionFileName])
        {
            using var input = Assets!.Open(name);
            using var output = File.Create(Path.Combine(folder, name));
            input.CopyTo(output);
        }

        var game = ClientProgram.Create(PackagedGame.Open(folder), Options(), new PhoneWindow());
        var view = (View)game.Services.GetService(typeof(View))!;
        SetContentView(view);
        game.Run();
    }

    // A Debug build takes an account from `adb shell am start`, so a tool can play without a keyboard.
    private PlayOptions Options() =>
#if DEBUG
        new()
        {
            User = Intent?.GetStringExtra("user"),
            Password = Intent?.GetStringExtra("password"),
            Character = Intent?.GetStringExtra("character"),
        };
#else
        new();
#endif
}
