using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Sejlvejr.Core;

namespace Sejlvejr;

public partial class App : Application
{
    private Mutex? singleInstance;
    private bool ownsMutex;
    private TrayController? tray;
    private readonly Storage storage = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Only one icon by the clock: a second start just exits.
        singleInstance = new Mutex(true, @"Local\Sejlvejr.Tray", out ownsMutex);
        if (!ownsMutex)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUnhandledException;
        Theme.Apply(Resources, Theme.IsDark());
        tray = new TrayController(storage);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // A tray app has no window to show a crash in; log it and keep the icon alive.
        storage.Log(e.Exception.ToString());
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        if (ownsMutex) singleInstance?.ReleaseMutex();
        singleInstance?.Dispose();
        base.OnExit(e);
    }
}
