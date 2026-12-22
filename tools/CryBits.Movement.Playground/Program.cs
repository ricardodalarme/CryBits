using CryBits.Movement.Playground;

// --screenshot <file> moves the character for a moment, saves one picture and exits.
var screenshot = args is ["--screenshot", var path] ? path : null;
using var game = new PlaygroundGame(screenshot);
game.Run();
