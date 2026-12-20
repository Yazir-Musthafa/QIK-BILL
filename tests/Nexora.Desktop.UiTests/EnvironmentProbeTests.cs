using Xunit;

namespace Nexora.Desktop.UiTests;

public sealed class EnvironmentProbeTests
{
    [Fact(DisplayName = "Windows desktop is interactive and UIA3 can see the desktop")]
    public void WindowsDesktopIsAvailable()
    {
        if (!System.OperatingSystem.IsWindows()) return;
        Assert.True(Environment.UserInteractive, "GitHub runner is not an interactive Windows session; FlaUI cannot drive the GUI here.");
        using var automation = new FlaUI.UIA3.UIA3Automation();
        var desktop = automation.GetDesktop();
        Assert.NotNull(desktop);
        Assert.False(string.IsNullOrWhiteSpace(desktop.Name), "UIA desktop was empty.");
        UiReport.Pass("Interactive Windows desktop and UIA3 desktop tree are available.");
    }
}
