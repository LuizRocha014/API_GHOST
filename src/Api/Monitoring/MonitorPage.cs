namespace Api.Monitoring;

/// <summary>A página do monitor (monitor.html, embutida na API: funciona sem internet).</summary>
public static class MonitorPage
{
    public static readonly string Html = Load();

    private static string Load()
    {
        using var s = typeof(MonitorPage).Assembly.GetManifestResourceStream("monitor.html");
        if (s is null) return "<h1>monitor.html não encontrado</h1>";
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
