using Xunit;

namespace Nexora.Desktop.UiTests;

public sealed class EndToEndUiTests
{
    [Fact(DisplayName = "Published app: setup, activate, navigate all screens, create data, relaunch persists")]
    public void FullUiWorkflow()
    {
        if (!OperatingSystem.IsWindows()) return; // runs on Windows CI; skipped elsewhere
        var name = "full-ui-workflow";
        using var s = Ui.Launch(name);
        try
        {
            Flows.CompleteSetup(s);
            Ui.Screenshot(s, name + "-after-setup");

            Flows.ActivateAsAdmin(s);
            Ui.Screenshot(s, name + "-after-activation");

            Flows.SignIn(s, "owner", "Owner@12345");
            Ui.AssertNoCrash(s);
            Ui.Screenshot(s, name + "-signed-in");

            // Navigate every available sidebar destination.
            string[] nav =
            [
                "Dashboard",
                "Sales invoices",
                "Customers",
                "Purchase bills",
                "Suppliers",
                "Products",
                "Stock",
                "Chart of accounts",
                "Vouchers",
                "Ledgers",
                "Trial balance",
                "Financial statements",
                "Bank reconciliation",
                "Cost centres",
                "Opening balances",
                "Expenses",
                "CRM",
                "Service jobs",
                "Reports",
                "Print centre",
                "Settings",
                "Help",
            ];

            var opened = new List<string>();
            var failed = new List<string>();
            foreach (var item in nav)
            {
                try
                {
                    Flows.OpenNav(s, item);
                    opened.Add(item);
                    UiReport.Pass("Screen rendered: " + item);
                    Ui.Screenshot(s, name + "-nav-" + Ui.Sanitize(item));
                }
                catch (Exception ex)
                {
                    Ui.Screenshot(s, name + "-nav-fail-" + Ui.Sanitize(item));
                    UiReport.Fail("Screen: " + item, ex);
                    failed.Add($"{item}: {ex.Message}");
                }
            }

            // Core data workflows.
            Flows.CreateCustomer(s, "Acme Traders", "29ABCDE1234F1Z5");
            Ui.AssertNoCrash(s);
            UiReport.Pass("Workflow: create and save customer; row visible in list.");
            Flows.CreateProduct(s, "SKU-UI-1", "UI Test Widget", "120", "80");
            Ui.AssertNoCrash(s);
            UiReport.Pass("Workflow: create and save product; row visible in list.");

            // DB assertions (persistence) while app is running.
            using (var db = Ui.OpenDb(s))
            {
                var customers = Ui.ScalarLong(db, "select count(*) from Parties where Name=$name", ("$name", "Acme Traders"));
                var products = Ui.ScalarLong(db, "select count(*) from Products where Sku=$sku", ("$sku", "SKU-UI-1"));
                Assert.True(customers >= 1, $"Customer not persisted (count={customers})");
                Assert.True(products >= 1, $"Product not persisted (count={products})");
            }

            var dataDir = s.DataDir;
            Ui.SaveLogs(s, name);
            s.Dispose();

            // Relaunch against same data dir to prove persistence across restart.
            using var s2 = Ui.LaunchAgainstData(name + "-relaunch", dataDir);
            Flows.SignIn(s2, "owner", "Owner@12345");
            Flows.OpenNav(s2, "Customers");
            Ui.WaitFor(() => s2.Main.FindFirstDescendant(s2.Cf.ByName("Acme Traders")), TimeSpan.FromSeconds(20), "Customer missing after relaunch.");
            Flows.OpenNav(s2, "Products");
            Ui.WaitFor(() => s2.Main.FindFirstDescendant(s2.Cf.ByName("UI Test Widget")), TimeSpan.FromSeconds(20), "Product missing after relaunch.");
            UiReport.Pass("Persistence: customer and product visible after app restart against same isolated database.");
            Ui.Screenshot(s2, name + "-relaunch-ok");
            Ui.SaveLogs(s2, name + "-relaunch");

            Assert.True(failed.Count == 0, "Navigation failures:\n" + string.Join("\n", failed));
            Assert.Equal(nav.Length, opened.Count);
        }
        catch
        {
            Ui.Screenshot(s, name + "-failure");
            Ui.SaveLogs(s, name);
            throw;
        }
        finally
        {
            UiReport.Save();
        }
    }
}
