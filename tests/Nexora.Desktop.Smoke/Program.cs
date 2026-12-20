using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Nexora.Desktop.Smoke;

/// <summary>
/// Windows-only STA smoke test. Logic tests cannot catch a broken XAML template: those fail only when
/// WPF parses and applies the template on a real dispatcher thread. This loads every view in the
/// assembly, forces a full measure/arrange/template pass, and fails if any dispatcher exception is
/// raised. Run in CI on Windows after every build.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var failures = new List<string>();

        var app = new App();
        app.InitializeComponent(); // Loads App.xaml resources, including all merged dictionaries and converters.
        Dispatcher.CurrentDispatcher.UnhandledException += (_, e) =>
        {
            failures.Add("DispatcherUnhandledException: " + e.Exception);
            e.Handled = true;
        };

        var assembly = typeof(App).Assembly;
        var passed = new List<string>();

        void Check(string name, FrameworkElement element)
        {
            try
            {
                element.Measure(new Size(1600, 900));
                element.Arrange(new Rect(0, 0, 1600, 900));
                element.ApplyTemplate();
                element.UpdateLayout();
                passed.Add(name);
            }
            catch (Exception exception)
            {
                failures.Add($"{name}: {exception}");
            }
        }

        // Every view-model → view mapping in ViewTemplates.xaml, which is how navigation creates views.
        foreach (ResourceDictionary dictionary in app.Resources.MergedDictionaries)
        {
            foreach (object? value in dictionary.Values)
            {
                if (value is not DataTemplate template) continue;
                var name = "DataTemplate " + template.DataType;
                try
                {
                    if (template.LoadContent() is FrameworkElement element) Check(name, element);
                }
                catch (Exception exception)
                {
                    failures.Add($"{name}: {exception}");
                }
            }
        }

        // Every UserControl with a parameterless constructor, including views not listed in the map.
        foreach (var type in assembly.GetTypes().Where(t =>
                     t.IsSubclassOf(typeof(UserControl)) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) is not null))
        {
            try
            {
                Check(type.FullName ?? type.Name, (FrameworkElement)Activator.CreateInstance(type)!);
            }
            catch (Exception exception)
            {
                failures.Add($"{type.FullName}: {exception}");
            }
        }

        if (failures.Count > 0)
        {
            Console.Error.WriteLine($"View smoke test FAILED with {failures.Count} problem(s):");
            foreach (var failure in failures) Console.Error.WriteLine("  " + failure);
            return 1;
        }

        Console.WriteLine($"View smoke test passed: {passed.Count} view instances loaded, templated and laid out on an STA thread.");
        return 0;
    }
}
