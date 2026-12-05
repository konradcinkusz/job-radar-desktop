using Kariera.AppHost;

// Developer-only composition root. Server-side services show up in the Aspire dashboard but are NOT started
// by default (explicit start). The desktop shell is Windows-only and is not an Aspire resource.
var builder = DistributedApplication.CreateBuilder(args);
KarieraAppModel.Build(builder);
builder.Build().Run();
