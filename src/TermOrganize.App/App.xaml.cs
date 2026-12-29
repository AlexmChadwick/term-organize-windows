// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using TermOrganize.Core;

namespace TermOrganize;

public partial class App : Application
{
    public static MainWindow? Window { get; private set; }
    public static AppSession Session { get; private set; } = null!;

    public App()
    {
        UnhandledException += (_, e) =>
        {
            if (ScreenshotSweep.Enabled)
            {
                ScreenshotSweep.WriteError(e.Exception);
                e.Handled = true;
                Environment.Exit(1);
            }
            e.Handled = true;
        };
        InitializeComponent();
        ScreenshotSweep.Log("app constructed");
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        ScreenshotSweep.Log("launch");
        var scratch = ScreenshotSweep.Enabled ? new DiagnosticStore() : null;
        if (scratch is not null) AppDomain.CurrentDomain.ProcessExit += (_, _) => scratch.Dispose();
        Session = new AppSession(scratch?.Store);
        Window = new MainWindow();
        Window.Activate();
        if (ScreenshotSweep.Enabled)
        {
            ScreenshotSweep.Log("sweep scheduled");
            _ = Window.RunScreenshotSweepAsync();
            return;
        }
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        Window.HandleActivation(activation);
        PlatformServices.Start(Window, Session);
    }
}
