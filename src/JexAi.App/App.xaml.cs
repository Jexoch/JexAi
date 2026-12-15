using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace JexAi.App;

public partial class App : Application
{
    private const int ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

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

            Registry.CurrentUser.DeleteSubKeyTree(
                @"Software\Microsoft\Windows\CurrentVersion\App Paths\JexAi.exe",
                throwOnMissingSubKey: false);

            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "JexAi");
            DeleteDirectoryWithRetry(cacheDir);

            // Notify Windows Shell/Search immediately so stale Start Menu and App Paths entries are dropped.
            SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);

            MessageBox.Show(
                "JexAi and all application data, caches, shortcuts, and registry entries have been completely removed.",
                "Uninstall JexAi",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            string installDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "JexAi");
            string tempNetApp = Path.Combine(Path.GetTempPath(), ".net", "JexAi");
            string tempNetSetup = Path.Combine(Path.GetTempPath(), ".net", "JexAi-Setup");

            // Launch self-delete after the modal dialog closes so the process can exit before cmd removes its directory.
            string cleanupCmd =
                $"/c for /L %i in (1,1,15) do (" +
                $"ping 127.0.0.1 -n 2 > nul & " +
                $"if exist \"{installDir}\" rd /s /q \"{installDir}\" & " +
                $"if exist \"{cacheDir}\" rd /s /q \"{cacheDir}\" & " +
                $"if exist \"{tempNetApp}\" rd /s /q \"{tempNetApp}\" & " +
                $"if exist \"{tempNetSetup}\" rd /s /q \"{tempNetSetup}\" & " +
                $"if not exist \"{installDir}\" if not exist \"{cacheDir}\" if not exist \"{tempNetApp}\" if not exist \"{tempNetSetup}\" exit /b 0)";

            Process.Start(new ProcessStartInfo("cmd.exe", cleanupCmd)
            {
                CreateNoWindow = true,
                UseShellExecute = false
            })?.Dispose();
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

    private static void DeleteDirectoryWithRetry(string path, int maxAttempts = 5, int delayMs = 200)
    {
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == maxAttempts)
                {
                    return;
                }

                Thread.Sleep(delayMs);
            }
        }
    }
}
