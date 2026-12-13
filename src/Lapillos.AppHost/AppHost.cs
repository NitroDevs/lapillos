// Runs the whole app on this machine: the server and the web app, with Aspire's dashboard for their logs.
var builder = DistributedApplication.CreateBuilder(args);

// The server's own launch profile gives it port 5180, which the web app's dev server sends /api to.
var server = builder.AddDotnetProject("server", "../Lapillos/Lapillos.csproj");

// The web app's dev script pins port 5183. Its packages aren't installed on every start: web-installer, in the
// dashboard, runs `npm ci` when started, which installs exactly what the lock file says and never changes it.
builder.AddJavaScriptApp("web", "../web")
    .WithNpm(install: false, installCommand: "ci")
    .WithHttpEndpoint(port: 5183, isProxied: false)
    .WithExternalHttpEndpoints()
    .WaitFor(server);

builder.Build().Run();
