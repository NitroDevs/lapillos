namespace Lapillos;

/// <summary>
/// Settings the server won't start without, so that a deploy with a setting forgotten stops, rather than runs open.
/// </summary>
public static class StartupChecks
{
    /// <summary>Throws <see cref="SettingsException"/>, naming every setting to fix, when any is wrong.</summary>
    public static void Check(
        IConfiguration config, IHostEnvironment environment, SignInSettings signIn, CloudflareAccess access, EmailSettings email,
        PublicLinkSettings publicLinks)
    {
        var problems = AllowedHostsProblems(config, environment).Concat(signIn.Problems()).Concat(email.Problems())
            .Concat(publicLinks.Problems()).Concat(access.Problems()).Concat(Readers.Problems(config))
            .Concat(config.BackupSettings().Problems()).Concat(DatabaseEndpoints.Problems(config)).Concat(SourceAccess.Problems(config)).Concat(AgentSourceLimits.Problems(config)).Concat(AssetSettings.Problems(config))
            .Concat(ClientAddresses.Problems(config))
            .ToList();
        if (problems.Count > 0)
        {
            throw new SettingsException(problems);
        }
    }

    /// <summary>
    /// Outside development, the server must answer only the addresses people use: <c>*</c> would let a page on any
    /// address reach it through a name that resolves to it. <c>AllowAnyHost=true</c> allows that on purpose.
    /// </summary>
    private static IEnumerable<string> AllowedHostsProblems(IConfiguration config, IHostEnvironment environment)
    {
        if (!environment.IsProduction() || config.GetValue<bool>("AllowAnyHost"))
        {
            yield break;
        }

        string[] hosts = (config["AllowedHosts"] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (hosts.Length == 0)
        {
            yield return "AllowedHosts is not set. Set it to the addresses people use, such as lapillos.example.com, " +
                "separated by semicolons.";
        }
        else if (hosts.Contains("*"))
        {
            yield return "AllowedHosts includes \"*\", so the server would answer any address. Set it to the addresses " +
                "people use, such as lapillos.example.com, separated by semicolons, or set AllowAnyHost=true to allow any " +
                "address on purpose.";
        }
    }
}
