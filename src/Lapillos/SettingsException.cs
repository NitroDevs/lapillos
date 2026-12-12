namespace Lapillos;

/// <summary>Settings the server won't start with. The message says which, and what to set.</summary>
public class SettingsException(IEnumerable<string> problems)
    : InvalidOperationException("Lapillos won't start until these settings are fixed:" + string.Concat(problems.Select(p => $"{Environment.NewLine}- {p}")))
{
    public SettingsException(string problem) : this([problem]) { }
}
