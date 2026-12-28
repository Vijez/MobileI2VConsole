
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Android.Util;
using System;

namespace MobileI2VConsole;

public partial class App : Application
{
    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("MOBILEI2V_CRASH",
                e.ExceptionObject?.ToString() ?? "Unknown exception");
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("MOBILEI2V_CRASH", e.Exception.ToString());
            e.SetObserved();
        };

        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        return new Window(new AppShell());
    }
}
