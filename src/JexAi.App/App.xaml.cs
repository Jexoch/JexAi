using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace JexAi.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            HandleUninstall();
            return;
        }

        new MainWindow().Show();
    }

    private void HandleUninstall()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        MessageBoxResult confirm = MessageBox.Show(
            "Uninstall JexAi from this computer?\n\nThis completely removes the application, shortcuts, registry entries, and all cached model/runtime files.",
            "Uninstall JexAi",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            Shutdown();
            return;
        }

        try
        {
            int currentPid = Environment.ProcessId;
            foreach (Process proc in Process.GetProcessesByName("JexAi"))
            {
                try
                {
                    if (proc.Id != currentPid && !proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(3000);
                    }
                }
                catch
                {
                    // Best-effort termination of other running JexAi instances
                }
                finally
                {
                    proc.Dispose();
                }
            }

            string desktopShortcut = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                "JexAi.lnk");
            if (File.Exists(desktopShortcut))
            {
                File.Delete(desktopShortcut);
            }

            string startMenuFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                "JexAi");
            if (Directory.Exists(startMenuFolder))
            {
                Directory.Delete(startMenuFolder, recursive: true);
            }

            string legacyStartMenuShortcut = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                "JexAi.lnk");
            if (File.Exists(legacyStartMenuShortcut))
            {
                File.Delete(legacyStartMenuShortcut);
            }

            Registry.CurrentUser.DeleteSubKeyTree(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\JexAi",
                throwOnMissingSubKey: false);

            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "JexAi");
            if (Directory.Exists(cacheDir))
            {
                Directory.Delete(cacheDir, recursive: true);
            }

            string installDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "JexAi");
            string tempNetApp = Path.Combine(Path.GetTempPath(), ".net", "JexAi");
            string tempNetSetup = Path.Combine(Path.GetTempPath(), ".net", "JexAi-Setup");

            string cleanupCmd =
                $"/c ping 127.0.0.1 -n 3 > nul & " +
                $"if exist \"{installDir}\" rd /s /q \"{installDir}\" & " +
                $"if exist \"{cacheDir}\" rd /s /q \"{cacheDir}\" & " +
                $"if exist \"{tempNetApp}\" rd /s /q \"{tempNetApp}\" & " +
                $"if exist \"{tempNetSetup}\" rd /s /q \"{tempNetSetup}\"";

            Process.Start(new ProcessStartInfo("cmd.exe", cleanupCmd)
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });

            MessageBox.Show(
                "JexAi and all application data, caches, shortcuts, and registry entries have been completely removed.",
                "Uninstall JexAi",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"An error occurred during uninstall:\n{ex.Message}",
                "Uninstall Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        Shutdown();
    }
}
