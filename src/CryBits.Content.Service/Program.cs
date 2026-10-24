var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.MapGet("/", () => "content service");
app.Run();

public partial class Program;
