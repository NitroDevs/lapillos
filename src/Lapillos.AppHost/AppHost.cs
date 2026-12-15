// Runs the whole app on this machine: the server and the web app, with Aspire's dashboard for their logs.
var builder = DistributedApplication.CreateBuilder(args);

// The server's own launch profile gives it port 5180, which the web app's dev server sends /api to. It is healthy once
// /health answers.
// The MCP server at /mcp, with its write tools, is on here, so an agent in this repository reaches it through .mcp.json
// with the token in .env, as in docs/mcp-server.md, "From this repository". Mcp__Enabled or Mcp__Write set before
// `aspire start` win, as false turns either off.
var server = builder.AddDotnetProject("server", "../Lapillos/Lapillos.csproj")
    .WithEnvironment("Mcp__Enabled", builder.Configuration["Mcp:Enabled"] ?? "true")
    .WithEnvironment("Mcp__Write", builder.Configuration["Mcp:Write"] ?? "true")
    .WithHttpHealthCheck("/health");

// The web app's dev script pins port 5183. Its packages aren't installed on every start: web-installer, in the
// dashboard, runs `npm ci` when started, which installs exactly what the lock file says and never changes it. It starts
// once the server is healthy, and is healthy itself once Vite serves the page, so a healthy web means the whole app is
// ready: `aspire wait web`.
builder.AddJavaScriptApp("web", "../web")
    .WithNpm(install: false, installCommand: "ci")
    .WithHttpEndpoint(port: 5183, isProxied: false)
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/")
    .WaitFor(server);

await builder.Build().RunAsync();
