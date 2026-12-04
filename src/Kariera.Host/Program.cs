using Kariera.Host.Composition;

// Manifest only: the host is built in HostApp, the services are registered in one place (Composition/RealServices.cs).
// Kariera:Mode = Real (default) uses the real modules, Demo the in-memory stubs.
var app = HostApp.Create(args, (services, configuration) => services.AddKarieraServices(configuration));
app.Run();

public partial class Program;
