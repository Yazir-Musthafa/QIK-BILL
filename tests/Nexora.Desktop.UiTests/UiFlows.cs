using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using Xunit;

namespace Nexora.Desktop.UiTests;

internal static class Flows
{
    public static void CompleteSetup(UiSession s)
    {
        Ui.ClickName(s, "Register new customer", TimeSpan.FromSeconds(30));
        Ui.SetTextById(s, "Setup.CompanyName", "UI Test Company");

        var state = Ui.ById(s, "Setup.State").AsComboBox();
        state.Expand();
        Wait.UntilInputIsProcessed(TimeSpan.FromMilliseconds(300));
        var items = state.Items;
        var idx = Array.FindIndex(items, i => i.Text.Contains("Karnataka", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = Array.FindIndex(items, i => !string.IsNullOrWhiteSpace(i.Text) && !i.Text.Contains("not set", StringComparison.OrdinalIgnoreCase));
        Assert.True(idx >= 0, "No state option was available.");
        state.Select(idx);
        Wait.UntilInputIsProcessed(TimeSpan.FromMilliseconds(300));
        Ui.Screenshot(s, "setup-company-filled");

        Ui.Click(s, "Setup.Next");
        Ui.ById(s, "Setup.DisplayName", TimeSpan.FromSeconds(15)); // confirm moved to admin step
        Ui.Screenshot(s, "setup-admin-step");

        Ui.SetTextById(s, "Setup.DisplayName", "Test Owner");
        Ui.SetTextById(s, "Setup.Username", "owner");
        var pwd = Ui.ById(s, "Setup.Password");
        pwd.Click();
        Wait.UntilInputIsProcessed();
        Keyboard.TypeSimultaneously(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL, FlaUI.Core.WindowsAPI.VirtualKeyShort.KEY_A);
        Keyboard.Type("SafePass@12345");
        Wait.UntilInputIsProcessed();
        var confirm = Ui.ById(s, "Setup.ConfirmPassword");
        confirm.Click();
        Wait.UntilInputIsProcessed();
        Keyboard.TypeSimultaneously(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL, FlaUI.Core.WindowsAPI.VirtualKeyShort.KEY_A);
        Keyboard.Type("SafePass@12345");
        Wait.UntilInputIsProcessed();
        Ui.Screenshot(s, "setup-admin-filled");

        Ui.Click(s, "Setup.Next");
        Ui.ById(s, "Setup.Finish", TimeSpan.FromSeconds(15)); // confirm moved to review step
        Ui.Screenshot(s, "setup-review-step");
        Ui.Click(s, "Setup.Finish", TimeSpan.FromSeconds(20));

        // After setup, activation is required; admin must activate.
        Ui.ByName(s, "Sign in", TimeSpan.FromSeconds(30));
        Ui.Screenshot(s, "setup-complete-login");
    }

    public static void ActivateAsAdmin(UiSession s)
    {
        Ui.ById(s, "Login.Username", TimeSpan.FromSeconds(30));
        Ui.SetTextById(s, "Login.Username", "admin");
        var pwd = Ui.ById(s, "Login.Password");
        pwd.Click();
        Wait.UntilInputIsProcessed();
        Keyboard.TypeSimultaneously(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL, FlaUI.Core.WindowsAPI.VirtualKeyShort.KEY_A);
        Keyboard.Type("admin@0987");
        Wait.UntilInputIsProcessed();
        Ui.Click(s, "Login.SignIn");
        Ui.ByName(s, "QIK Suite · Admin", TimeSpan.FromSeconds(30));
        Ui.Screenshot(s, "admin-console");
        Ui.SetTextById(s, "Admin.Note", "Automated UI test activation");
        Ui.Click(s, "Admin.Activate");
        Ui.WaitFor(() => Ui.ByNameMaybe(s, "Active", TimeSpan.FromSeconds(1)), TimeSpan.FromSeconds(20), "Activation status did not become Active.");
        Ui.Screenshot(s, "admin-activated");
        Ui.Click(s, "Admin.SignOut");
        Ui.ByName(s, "Sign in", TimeSpan.FromSeconds(20));
    }

    public static void SignIn(UiSession s, string user, string password)
    {
        // A previous authenticated session can resume after relaunch; that is itself valid.
        if (Ui.ByIdMaybe(s, "Shell.Root", TimeSpan.FromSeconds(3)) is not null) return;
        Ui.ById(s, "Login.Username", TimeSpan.FromSeconds(30));
        Ui.SetTextById(s, "Login.Username", user);
        Ui.ById(s, "Login.Password").Focus();
        Keyboard.TypeSimultaneously(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL, FlaUI.Core.WindowsAPI.VirtualKeyShort.KEY_A);
        Keyboard.Type(password);
        Wait.UntilInputIsProcessed();
        Ui.Click(s, "Login.SignIn");
        Ui.ById(s, "Shell.Root", TimeSpan.FromSeconds(40));
    }

    public static void OpenNav(UiSession s, string label)
    {
        // List item by name in the sidebar.
        var item = Ui.WaitFor(() => s.Main.FindFirstDescendant(s.Cf.ByName(label)), TimeSpan.FromSeconds(20), $"Nav item '{label}' not found.");
        item.Click();
        Wait.UntilInputIsProcessed(TimeSpan.FromMilliseconds(400));
        Ui.AssertNoCrash(s);
    }

    public static void ExpectVisible(UiSession s, string name)
        => Ui.ByName(s, name, TimeSpan.FromSeconds(15));

    public static void CreateCustomer(UiSession s, string name, string gstin = "29ABCDE1234F1Z5")
    {
        OpenNav(s, "Customers");
        ExpectVisible(s, "Customers");
        Ui.ClickName(s, "New customer");
        SetFieldNearLabel(s, "Name", name);
        SetFieldNearLabel(s, "GSTIN", gstin);
        SetFieldNearLabel(s, "Phone", "9999900000");
        Ui.ClickName(s, "Save");
        Ui.WaitFor(() => s.Main.FindFirstDescendant(s.Cf.ByName(name)), TimeSpan.FromSeconds(20), $"Saved customer '{name}' not visible in list.");
    }

    public static void CreateProduct(UiSession s, string sku, string name, string sell = "100", string purchase = "70")
    {
        OpenNav(s, "Products");
        ExpectVisible(s, "Products");
        Ui.ClickName(s, "New product");
        s.SetTextByIdOrName("SKU", sku);
        s.SetTextByIdOrName("Product name", name);
        s.SetTextByIdOrName("Selling price", sell);
        s.SetTextByIdOrName("Purchase price", purchase);
        Ui.ClickName(s, "Save product");
        Ui.WaitFor(() => s.Main.FindFirstDescendant(s.Cf.ByName(name)), TimeSpan.FromSeconds(20), $"Saved product '{name}' not visible in list.");
    }

    public static void SetFieldNearLabel(UiSession s, string label, string value)
    {
        // Find edit whose AutomationProperties.Name == label.
        var el = Ui.WaitFor(() => s.Main.FindFirstDescendant(s.Cf.ByName(label).And(s.Cf.ByControlType(ControlType.Edit))),
            TimeSpan.FromSeconds(10), $"Field '{label}' not found.");
        Ui.ClearAndType(el, value);
    }
}

internal static class UiExt
{
    public static void SetTextByIdOrName(this UiSession s, string name, string value)
    {
        var el = Ui.Maybe(() => s.Main.FindFirstDescendant(s.Cf.ByAutomationId(name).And(s.Cf.ByControlType(ControlType.Edit))), TimeSpan.FromSeconds(1))
            ?? Ui.Maybe(() => s.Main.FindFirstDescendant(s.Cf.ByName(name).And(s.Cf.ByControlType(ControlType.Edit))), TimeSpan.FromSeconds(2))
            ?? Ui.Maybe(() => s.Main.FindFirstDescendant(s.Cf.ByName(name).And(s.Cf.ByControlType(ControlType.ComboBox))), TimeSpan.FromSeconds(1));
        if (el is null) throw new InvalidOperationException($"Field '{name}' not found.");
        Ui.ClearAndType(el, value);
    }
}
