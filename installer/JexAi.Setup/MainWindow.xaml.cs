using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace JexAi.Setup;

public partial class MainWindow : Window
{
    private const string AppName = "JexAi";
    private const string AppVersion = "1.0.0";
    private const string ExeName = "JexAi.exe";
    private const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\JexAi";

    private readonly string _installDir;
    private readonly string _installedExePath;
    private readonly string _desktopShortcutPath;
    private readonly string _startMenuFolder;
    private readonly string _startMenuAppShortcutPath;
    private readonly string _startMenuUninstallShortcutPath;
    private readonly string _legacyStartMenuShortcutPath;
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();

        _installDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            AppName);
        _installedExePath = Path.Combine(_installDir, ExeName);
        _desktopShortcutPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            $"{AppName}.lnk");
        _startMenuFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            AppName);
        _startMenuAppShortcutPath = Path.Combine(_startMenuFolder, $"{AppName}.lnk");
        _startMenuUninstallShortcutPath = Path.Combine(_startMenuFolder, $"Uninstall {AppName}.lnk");
        _legacyStartMenuShortcutPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            $"{AppName}.lnk");

        InstallPathText.Text = _installDir;
        RefreshInstalledState();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);

        try
        {
            string tempNetSetup = Path.Combine(Path.GetTempPath(), ".net", "JexAi-Setup");
            Process.Start(new ProcessStartInfo(
                "cmd.exe",
                $"/c ping 127.0.0.1 -n 3 > nul & if exist \"{tempNetSetup}\" rd /s /q \"{tempNetSetup}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch
        {
            // Best-effort temp cleanup after setup exits
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isBusy)
        {
            Close();
        }
    }

    private void RefreshInstalledState()
    {
        bool isInstalled = File.Exists(_installedExePath);
        InstallButton.Content = isInstalled ? "Reinstall / Update" : "Install";
        UninstallButton.Visibility = isInstalled ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = isInstalled
            ? "JexAi is currently installed. You can update or uninstall it."
            : "Ready to install JexAi on this computer.";
    }

    private void SetBusy(bool busy, string statusMessage, bool indeterminate)
    {
        _isBusy = busy;
        InstallButton.IsEnabled = !busy;
        UninstallButton.IsEnabled = !busy;
        CancelOrCloseButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        DesktopShortcutCheck.IsEnabled = !busy;
        StartMenuShortcutCheck.IsEnabled = !busy;
        LaunchAfterInstallCheck.IsEnabled = !busy;

        StatusText.Text = statusMessage;
        SetupProgressBar.IsIndeterminate = indeterminate;
        if (!indeterminate && !busy)
        {
            SetupProgressBar.Value = 100;
        }
    }

    private async void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        bool createDesktop = DesktopShortcutCheck.IsChecked == true;
        bool createStartMenu = StartMenuShortcutCheck.IsChecked == true;
        bool launchAfter = LaunchAfterInstallCheck.IsChecked == true;

        SetBusy(true, "Extracting application package...", indeterminate: true);

        try
        {
            await Task.Run(() =>
            {
                TerminateRunningInstances();

                Directory.CreateDirectory(_installDir);
                using Stream? payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(ExeName);
                if (payload is null)
                {
                    throw new FileNotFoundException($"Embedded application payload '{ExeName}' was not found.");
                }

                string tempExePath = _installedExePath + ".tmp";
                using (FileStream fs = File.Create(tempExePath))
                {
                    payload.CopyTo(fs);
                }
                File.Move(tempExePath, _installedExePath, overwrite: true);

                long fileSizeBytes = new FileInfo(_installedExePath).Length;

                if (File.Exists(_legacyStartMenuShortcutPath))
                {
                    File.Delete(_legacyStartMenuShortcutPath);
                }

                if (createDesktop)
                {
                    CreateShortcut(
                        _desktopShortcutPath,
                        _installedExePath,
                        _installDir,
                        description: "JexAi — Aircraft Surface Defect Detection");
                }

                if (createStartMenu)
                {
                    Directory.CreateDirectory(_startMenuFolder);
                    CreateShortcut(
                        _startMenuAppShortcutPath,
                        _installedExePath,
                        _installDir,
                        description: "JexAi — Aircraft Surface Defect Detection");
                    CreateShortcut(
                        _startMenuUninstallShortcutPath,
                        _installedExePath,
                        _installDir,
                        arguments: "--uninstall",
                        description: "Uninstall JexAi");
                }

                WriteUninstallRegistryEntry(fileSizeBytes);
            });

            if (launchAfter)
            {
                Process.Start(new ProcessStartInfo(_installedExePath)
                {
                    WorkingDirectory = _installDir,
                    UseShellExecute = true
                });
                Close();
                return;
            }

            SetBusy(false, "Installation complete.", indeterminate: false);
            CancelOrCloseButton.Content = "Close";
            RefreshInstalledState();
            StatusText.Text = "Installation complete.";
        }
        catch (Exception ex)
        {
            SetBusy(false, $"Installation failed: {ex.Message}", indeterminate: false);
            SetupProgressBar.Value = 0;
            MessageBox.Show(
                this,
                $"Installation failed:\n{ex.Message}",
                "JexAi Setup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        MessageBoxResult confirm = MessageBox.Show(
            this,
            "Uninstall JexAi from this computer?\n\nThis completely removes the application, shortcuts, registry entries, and all cached model/runtime files.",
            "Uninstall JexAi",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        SetBusy(true, "Uninstalling JexAi...", indeterminate: true);

        try
        {
            await Task.Run(() =>
            {
                TerminateRunningInstances();

                if (File.Exists(_desktopShortcutPath))
                {
                    File.Delete(_desktopShortcutPath);
                }

                if (Directory.Exists(_startMenuFolder))
                {
                    Directory.Delete(_startMenuFolder, recursive: true);
                }

                if (File.Exists(_legacyStartMenuShortcutPath))
                {
                    File.Delete(_legacyStartMenuShortcutPath);
                }

                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppName);
                if (Directory.Exists(cacheDir))
                {
                    Directory.Delete(cacheDir, recursive: true);
                }

                if (Directory.Exists(_installDir))
                {
                    Directory.Delete(_installDir, recursive: true);
                }

                string tempNetApp = Path.Combine(Path.GetTempPath(), ".net", AppName);
                if (Directory.Exists(tempNetApp))
                {
                    Directory.Delete(tempNetApp, recursive: true);
                }

                Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKey, throwOnMissingSubKey: false);
            });

            SetBusy(false, "JexAi has been uninstalled.", indeterminate: false);
            CancelOrCloseButton.Content = "Close";
            RefreshInstalledState();
            StatusText.Text = "JexAi has been completely uninstalled.";
        }
        catch (Exception ex)
        {
            SetBusy(false, $"Uninstall failed: {ex.Message}", indeterminate: false);
            SetupProgressBar.Value = 0;
            MessageBox.Show(
                this,
                $"Uninstall failed:\n{ex.Message}",
                "JexAi Setup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private static void TerminateRunningInstances()
    {
        foreach (Process proc in Process.GetProcessesByName(AppName))
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
            }
            catch
            {
                // Best-effort process termination before overwriting or deleting files
            }
            finally
            {
                proc.Dispose();
            }
        }
    }

    private static void CreateShortcut(
        string shortcutPath,
        string targetPath,
        string workingDir,
        string? arguments = null,
        string? description = null)
    {
        string? dir = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null)
        {
            throw new InvalidOperationException("Windows Script Host shell is unavailable.");
        }

        object? shellObj = Activator.CreateInstance(shellType);
        if (shellObj is null)
        {
            throw new InvalidOperationException("Failed to initialize Windows Script Host shell.");
        }

        try
        {
            dynamic shell = shellObj;
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            try
            {
                shortcut.TargetPath = targetPath;
                shortcut.WorkingDirectory = workingDir;
                shortcut.IconLocation = $"{targetPath},0";
                if (!string.IsNullOrWhiteSpace(arguments))
                {
                    shortcut.Arguments = arguments;
                }
                if (!string.IsNullOrWhiteSpace(description))
                {
                    shortcut.Description = description;
                }
                shortcut.Save();
            }
            finally
            {
                if (Marshal.IsComObject(shortcut))
                {
                    Marshal.FinalReleaseComObject(shortcut);
                }
            }
        }
        finally
        {
            if (Marshal.IsComObject(shellObj))
            {
                Marshal.FinalReleaseComObject(shellObj);
            }
        }
    }

    private void WriteUninstallRegistryEntry(long fileSizeBytes)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallRegKey);
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", AppVersion);
        key.SetValue("Publisher", AppName);
        key.SetValue("DisplayIcon", $"{_installedExePath},0");
        key.SetValue("InstallLocation", _installDir);
        key.SetValue("UninstallString", $"\"{_installedExePath}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(fileSizeBytes / 1024), RegistryValueKind.DWord);
    }
}
