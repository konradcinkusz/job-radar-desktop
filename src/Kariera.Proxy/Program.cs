using Kariera.Contracts;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.MapGet(Routes.Health, () => Results.Ok(new { status = "ok" }));
app.Run();

public partial class Program;
