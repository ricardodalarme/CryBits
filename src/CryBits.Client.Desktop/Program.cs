using CryBits.Client.Desktop;
using CryBits.Client.Desktop.Window;
using CryBits.Client.Startup;

try
{
    LaunchOptions options = LaunchOptions.Parse(args);
    await using DesktopClient desktop = DesktopClient.Create(options);
    return ClientProgram.Run(desktop.Client, options.Play, new DesktopWindow(options.Size.Width, options.Size.Height));
}
catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or FormatException or InvalidOperationException)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
