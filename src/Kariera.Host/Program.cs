using Kariera.Host.Composition;

// Manifest only: the host is built in HostApp, the services are registered in one place (Composition/StubServices.cs).
// The integrator replaces AddStubServices with the registration of the real modules.
var app = HostApp.Create(args, services => services.AddStubServices());
app.Run();

public partial class Program;
