
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Android.Util;
using System;
using System.Threading.Tasks;

namespace MobileI2VConsole;

public partial class App : Application
{
    private const string LogTag = "MOBILEI2V_CRASH";

    public App()
    {
        RegisterExceptionHandlers();

        Log.Info(LogTag, "App constructor started.");

        try
        {
            InitializeComponent();

            Log.Info(LogTag, "App InitializeComponent succeeded.");
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"App initialization failed: {ex}");
            throw;
        }
    }

    private static void RegisterExceptionHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error(
                LogTag,
                $"Unhandled exception: {e.ExceptionObject}");
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(
                LogTag,
                $"Unobserved task exception: {e.Exception}");

            e.SetObserved();
        };
    }

    protected override Window CreateWindow(
        IActivationState? activationState)
    {
        Log.Info(LogTag, "CreateWindow started.");

        try
        {
            var shell = new AppShell();

            Log.Info(LogTag, "AppShell created successfully.");

            var window = new Window(shell);

            Log.Info(LogTag, "Application window created successfully.");

            return window;
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"CreateWindow failed: {ex}");
            throw;
        }
    }
}
