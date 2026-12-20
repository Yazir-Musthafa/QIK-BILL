using System.Diagnostics;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.UIA3;
using Microsoft.Data.Sqlite;

namespace Nexora.Desktop.UiTests;

internal sealed class UiSession : IDisposable
{
    public required UIA3Automation Automation { get; init; }
    public required Application App { get; init; }
    public required string DataDir { get; init; }
    public required string ArtifactsDir { get; init; }
    public Window Main => App.GetMainWindow(Automation, TimeSpan.FromSeconds(30))
        ?? throw new InvalidOperationException("Main window was not available.");
    public ConditionFactory Cf => Automation.ConditionFactory;

    public void Dispose()
    {
        try { if (!App.HasExited) App.Close(); } catch { }
        try { if (!App.HasExited) App.Kill(); } catch { }
        Automation.Dispose();
    }
}

internal static class Ui
{
    public static string ExePath => Environment.GetEnvironmentVariable("QIK_UI_EXE")
        ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "publish", "win-x64", "QIKSuite.exe"));

    public static UiSession Launch(string testName)
    {
        var root = Path.Combine(Path.GetTempPath(), "qik-ui-tests", Sanitize(testName) + "-" + Guid.NewGuid().ToString("N")[..8]);
        var dataDir = Path.Combine(root, "data");
        Directory.CreateDirectory(dataDir);
        return LaunchAgainstData(testName, dataDir);
    }

    public static UiSession LaunchAgainstData(string testName, string dataDir)
    {
        var exe = ExePath;
        if (!File.Exists(exe)) throw new FileNotFoundException($"Published app not found: {exe}. Set QIK_UI_EXE or publish win-x64.", exe);

        var artifacts = Environment.GetEnvironmentVariable("QIK_UI_ARTIFACTS")
            ?? Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")), "artifacts", "ui-tests");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(artifacts);

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        psi.Environment["QIKSUITE_DATA_DIR"] = dataDir;

        var automation = new UIA3Automation();
        var app = Application.Launch(psi);
        return new UiSession { Automation = automation, App = app, DataDir = dataDir, ArtifactsDir = artifacts };
    }

    public static void Screenshot(UiSession s, string name)
    {
        try
        {
            var file = Path.Combine(s.ArtifactsDir, Sanitize(name) + ".png");
            var image = FlaUI.Core.Capturing.Capture.Screen();
            image.ToFile(file);
        }
        catch
        {
            // Best effort; screenshot failure must not hide the real test failure.
        }
    }

    public static void SaveLogs(UiSession s, string name)
    {
        try
        {
            var logs = Path.Combine(s.DataDir, "logs");
            if (!Directory.Exists(logs)) return;
            var dest = Path.Combine(s.ArtifactsDir, Sanitize(name) + "-logs");
            Directory.CreateDirectory(dest);
            foreach (var f in Directory.GetFiles(logs)) File.Copy(f, Path.Combine(dest, Path.GetFileName(f)), overwrite: true);
        }
        catch { }
    }

    public static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        return name.Replace(' ', '-').ToLowerInvariant();
    }

    public static AutomationElement WaitFor(Func<AutomationElement?> find, TimeSpan? timeout = null, string? because = null)
    {
        var result = Retry.WhileNull(find, timeout ?? TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(250), throwOnTimeout: false);
        if (result.Success && result.Result is not null) return result.Result;
        throw new TimeoutException(because ?? "Expected UI element was not found.");
    }

    public static AutomationElement? Maybe(Func<AutomationElement?> find, TimeSpan? timeout = null)
    {
        var result = Retry.WhileNull(find, timeout ?? TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(200), throwOnTimeout: false);
        return result.Success ? result.Result : null;
    }

    public static void WaitGone(Func<AutomationElement?> find, TimeSpan? timeout = null)
    {
        Retry.WhileNotNull(find, timeout ?? TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(250), throwOnTimeout: false);
    }

    public static AutomationElement ById(UiSession s, string automationId, TimeSpan? timeout = null)
        => WaitFor(() => s.Main.FindFirstDescendant(s.Cf.ByAutomationId(automationId)), timeout, $"AutomationId '{automationId}' not found.");

    public static AutomationElement? ByIdMaybe(UiSession s, string automationId, TimeSpan? timeout = null)
        => Maybe(() => s.Main.FindFirstDescendant(s.Cf.ByAutomationId(automationId)), timeout);

    public static AutomationElement ByName(UiSession s, string name, TimeSpan? timeout = null)
        => WaitFor(() => s.Main.FindFirstDescendant(s.Cf.ByName(name)), timeout, $"Name '{name}' not found.");

    public static AutomationElement? ByNameMaybe(UiSession s, string name, TimeSpan? timeout = null)
        => Maybe(() => s.Main.FindFirstDescendant(s.Cf.ByName(name)), timeout);

    public static void Click(UiSession s, string automationId, TimeSpan? timeout = null)
    {
        var el = ById(s, automationId, timeout);
        if (el.Patterns.Invoke.IsSupported) el.Patterns.Invoke.Pattern.Invoke();
        else el.Click();
    }

    public static void ClickName(UiSession s, string name, TimeSpan? timeout = null)
    {
        var el = ByName(s, name, timeout);
        if (el.Patterns.Invoke.IsSupported) el.Patterns.Invoke.Pattern.Invoke();
        else el.Click();
    }

    public static void SetText(AutomationElement el, string value)
    {
        el.Focus();
        if (el.Patterns.Value.IsSupported)
        {
            el.Patterns.Value.Pattern.SetValue(string.Empty);
            el.Patterns.Value.Pattern.SetValue(value);
            return;
        }
        el.AsTextBox().Text = value;
    }

    public static void SetTextById(UiSession s, string automationId, string value, TimeSpan? timeout = null)
        => SetText(ById(s, automationId, timeout), value);

    public static void ClearAndType(AutomationElement el, string value)
    {
        el.Focus();
        Wait.UntilInputIsProcessed();
        Keyboard.TypeSimultaneously(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL, FlaUI.Core.WindowsAPI.VirtualKeyShort.KEY_A);
        Keyboard.Type(value);
        Wait.UntilInputIsProcessed();
    }

    public static void AssertNoCrash(UiSession s)
    {
        // Fatal dialog title is "QIK Suite needs to close" / "QIK Suite could not start".
        var desktop = s.Automation.GetDesktop();
        var fatal = desktop.FindAllChildren().FirstOrDefault(w =>
        {
            try { var n = w.Name; return n.Contains("needs to close", StringComparison.OrdinalIgnoreCase) || n.Contains("could not start", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        });
        if (fatal is not null)
        {
            Screenshot(s, "fatal-dialog");
            throw new InvalidOperationException($"Fatal dialog appeared: {fatal.Name}");
        }
        if (s.App.HasExited) throw new InvalidOperationException($"App exited unexpectedly with code {s.App.ExitCode}.");
    }

    public static void SelectComboItem(UiSession s, string automationId, string itemTextContains)
    {
        var combo = ById(s, automationId).AsComboBox();
        combo.Expand();
        Wait.UntilInputIsProcessed(TimeSpan.FromMilliseconds(300));
        var idx = -1;
        Retry.WhileTrue(() => {
            idx = combo.Items.Select((item, pos) => (item, pos)).FirstOrDefault(x => x.item.Text.Contains(itemTextContains, StringComparison.OrdinalIgnoreCase)).pos;
            return idx < 0;
        }, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200), throwOnTimeout: false);
        if (idx < 0) throw new TimeoutException($"Combo item containing '{itemTextContains}' not found in {automationId}.");
        combo.Select(idx);
        Wait.UntilInputIsProcessed(TimeSpan.FromMilliseconds(200));
    }

    public static SqliteConnection OpenDb(UiSession s)
    {
        var path = Path.Combine(s.DataDir, "qiksuite.db");
        var conn = new SqliteConnection($"Data Source={path}");
        conn.Open();
        return conn;
    }

    public static long ScalarLong(SqliteConnection conn, string sql, params (string name, object value)[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
}
