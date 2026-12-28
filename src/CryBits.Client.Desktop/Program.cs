using CryBits.Client.Desktop;
using CryBits.Client.Desktop.Window;
using CryBits.Client.Startup;

try
{
    var options = LaunchOptions.ForProgram(args, AppContext.BaseDirectory);
    await using var desktop = DesktopClient.Create(options);
    return ClientProgram.Run(desktop.Client, options.Play, new DesktopWindow(options.Size.Width, options.Size.Height));
}
catch (Exception exception)
    when (exception
            is ArgumentException
                or InvalidDataException
                or IOException
                or FormatException
                or InvalidOperationException
    )
{
    await Console.Error.WriteLineAsync(exception.Message).ConfigureAwait(false);
    return 1;
}
