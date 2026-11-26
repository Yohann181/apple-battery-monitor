using System.Diagnostics;
using AppleBatteryMonitor.Core.Diagnostics;
using AppleBatteryMonitor.Platform;
using AppleBatteryMonitor.Services;

namespace AppleBatteryMonitor;

internal static class Program
{
    /// <summary>Command-line switches.</summary>
    private sealed record Options(bool Background, bool Uninstall, bool Quiet, bool Installed, bool Portable)
    {
        public static Options Parse(string[] args)
        {
            bool Has(string flag) => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
            return new Options(
                Background: Has(StartupManager.BackgroundFlag),
                Uninstall: Has(Installer.UninstallFlag),
                Quiet: Has(Installer.QuietFlag),
                Installed: Has(Installer.InstalledFlag),
                Portable: Has("--portable"));
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        var log = new FileLog(AppInfo.LogFile);
        Application.ThreadException += (_, e) => log.Error("Exception non gérée (interface)", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            log.Error("Exception fatale", e.ExceptionObject as Exception);
            log.Dispose();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            log.Error("Tâche en échec non observée", e.Exception);
            e.SetObserved();
        };

        try
        {
            var options = Options.Parse(args);
            if (options.Uninstall)
            {
                return Installer.Uninstall(options.Quiet, log);
            }

            using var instance = new SingleInstance();
            if (!instance.IsFirst)
            {
                // Already running: bring its window up (notification click, Start menu…).
                if (!options.Background)
                {
                    SingleInstance.SignalShow();
                }

                return 0;
            }

            if (!AppInfo.IsRunningInstalled && !options.Portable && !options.Installed)
            {
                switch (FirstRun(log))
                {
                    case FirstRunChoice.LaunchInstalled:
                        // Release the lock first, or the installed copy would think it is a
                        // second instance and quit immediately.
                        instance.Release();
                        Process.Start(new ProcessStartInfo(AppInfo.InstalledExePath, Installer.InstalledFlag) { UseShellExecute = false });
                        return 0;
                    case FirstRunChoice.Cancel:
                        return 0;
                    case FirstRunChoice.Portable:
                    default:
                        break;
                }
            }

            Win32.SetCurrentProcessExplicitAppUserModelID(AppInfo.AppUserModelId);
            Registration.Ensure(log);

            var showOnStart = !options.Background;
            Application.Run(new TrayApp(log, instance, showOnStart));
            return 0;
        }
        catch (Exception ex)
        {
            log.Error("Arrêt sur erreur", ex);
            TaskDialog.ShowDialog(new TaskDialogPage
            {
                Caption = AppInfo.Name,
                Heading = "Une erreur inattendue a arrêté l'application",
                Text = ex.Message + "\n\nLe détail est enregistré dans le journal : " + AppInfo.LogFile,
                Icon = TaskDialogIcon.Error,
            });
            return 1;
        }
        finally
        {
            log.Dispose();
        }
    }

    private enum FirstRunChoice
    {
        LaunchInstalled,
        Portable,
        Cancel,
    }

    /// <summary>
    /// Started from a downloaded copy: offer to install (recommended), update an older installed
    /// version, or just open the installed one.
    /// </summary>
    private static FirstRunChoice FirstRun(FileLog log)
    {
        var installed = Installer.InstalledVersion;
        var current = Installer.CurrentVersion;

        if (installed is not null && installed >= current)
        {
            // Same or newer version already installed: open it instead of running two copies.
            log.Info("Version installée identique ou plus récente : ouverture de celle-ci");
            return FirstRunChoice.LaunchInstalled;
        }

        var startup = new TaskDialogVerificationCheckBox("Lancer au démarrage de Windows", true);
        var install = new TaskDialogCommandLinkButton(
            installed is null ? "Installer" : $"Mettre à jour vers la version {AppInfo.Version}",
            installed is null
                ? "Recommandé. Pour votre compte uniquement, sans droits administrateur. Désinstallable depuis Paramètres › Applications."
                : $"Remplace la version {installed.ToString(3)} installée, en conservant vos réglages.");
        var portable = new TaskDialogCommandLinkButton("Essayer sans installer", "L'application tourne depuis ce dossier ; le lancement au démarrage n'est pas proposé.");

        var page = new TaskDialogPage
        {
            Caption = AppInfo.Name,
            Heading = installed is null ? $"Bienvenue dans {AppInfo.Name}" : "Une version plus récente est prête",
            Text = "Le niveau de batterie de votre Magic Trackpad, en permanence dans la zone de notification, avec des alertes avant qu'il ne s'éteigne.",
            Icon = TaskDialogIcon.Information,
            Verification = startup,
            Buttons = { install, portable, TaskDialogButton.Cancel },
            DefaultButton = install,
            AllowCancel = true,
        };

        var result = TaskDialog.ShowDialog(page);
        if (result == install)
        {
            return Installer.Install(startup.Checked, log) ? FirstRunChoice.LaunchInstalled : FirstRunChoice.Cancel;
        }

        return result == portable ? FirstRunChoice.Portable : FirstRunChoice.Cancel;
    }
}
