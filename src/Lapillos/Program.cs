using Lapillos;

if (args is ["--render-diagram"])
{
    return await Diagrams.RunWorkerAsync();
}

if (args is [PdfText.Argument])
{
    return await PdfText.RunWorkerAsync();
}

try
{
    var app = await LapillosApp.BuildAsync(args);
    await app.RunAsync();
}
catch (SettingsException e)
{
    // Said plainly, without a stack trace, as the settings are the whole problem.
    await Console.Error.WriteLineAsync(e.Message);
    return 1;
}
return 0;
