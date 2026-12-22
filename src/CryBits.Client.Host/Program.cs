using CryBits.Client.Host;

try
{
    LaunchOptions options = LaunchOptions.Parse(args);
    await using ClientGraph client = ClientGraph.Create(options);
    using var game = new CryBitsGame(client, options);
    game.Run();
    if (game.ScriptFailure is { } failure)
    {
        Console.Error.WriteLine(failure);
        return 1;
    }

    return 0;
}
catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or FormatException)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
