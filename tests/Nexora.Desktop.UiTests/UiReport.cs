namespace Nexora.Desktop.UiTests;

internal static class UiReport
{
    private static readonly object Gate = new();
    private static readonly List<string> Passing = [];
    private static readonly List<string> Failing = [];

    public static string ArtifactsDir => Environment.GetEnvironmentVariable("QIK_UI_ARTIFACTS")
        ?? Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")), "artifacts", "ui-tests");

    public static void Pass(string item)
    {
        lock (Gate) { Passing.Add(item); }
    }

    public static void Fail(string item, Exception exception)
    {
        lock (Gate) { Failing.Add($"{item}: {exception.GetType().Name}: {exception.Message}"); }
    }

    public static void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(ArtifactsDir);
            var lines = new List<string>
            {
                "# QIK Suite Windows UI test report",
                "",
                $"Generated: {DateTimeOffset.UtcNow:O}",
                "",
                "This test launched the published QIKSuite.exe on a real Windows desktop through UIA3/FlaUI. It uses an isolated data directory and never touches real customer data.",
                "",
                "## Passed",
                ""
            };
            lines.AddRange(Passing.Count == 0 ? ["(none)"] : Passing.Select(x => "- " + x));
            lines.AddRange(["", "## Failed", ""]);
            lines.AddRange(Failing.Count == 0 ? ["(none)"] : Failing.Select(x => "- " + x));
            File.WriteAllText(Path.Combine(ArtifactsDir, "UI-TEST-REPORT.md"), string.Join("\n", lines));
        }
        catch
        {
            // Reporting must never hide the test result.
        }
    }
}
