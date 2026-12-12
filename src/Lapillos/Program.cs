using Lapillos;

try
{
    var app = await LapillosApp.BuildAsync(args);
    app.Run();
}
catch (SettingsException e)
{
    // Said plainly, without a stack trace, as the settings are the whole problem.
    Console.Error.WriteLine(e.Message);
    return 1;
}
return 0;
