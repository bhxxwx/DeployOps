using DeployOps.Server.Hosting;
using Serilog;

var app = DeployOpsServerHost.BuildApp(args);
try
{
    app.Run();
}
finally
{
    Log.CloseAndFlush();
}

public partial class Program;
