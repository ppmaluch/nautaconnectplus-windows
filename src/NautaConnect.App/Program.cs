using System;
using System.Threading;
using System.Windows.Forms;
using NautaConnect.Core;

namespace NautaConnect.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // One tray icon per user session.
        using var mutex = new Mutex(true, @"Local\NautaConnectPlus.SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            return;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // Installed up front so awaits in the tray context resume on the UI thread.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        L10n.Language = SessionStore.Default.Language;

        using var context = new TrayAppContext();
        Application.Run(context);
    }
}
