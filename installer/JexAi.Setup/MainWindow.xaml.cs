using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace JexAi.Setup;

public partial class MainWindow : Window
{
    private const string AppName = "JexAi";
    private const string AppVersion = "2.0.0";
    private const string ExeName = "JexAi.exe";
    private const string AppDescription = "JexAi - Aircraft Surface Defect Detection";
    private const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\JexAi";
    private const string AppPathsRegKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\JexAi.exe";

    private const uint SHCNE_UPDATEDIR = 0x00001000;
    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const uint SHCNF_PATHW = 0x0005;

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
            if (!Directory.Exists(tempNetSetup))
            {
                return;
            }

            string cleanupCmd =
                $"/c for /L %i in (1,1,10) do (" +
                $"ping 127.0.0.1 -n 2 > nul & " +
                $"if exist \"{tempNetSetup}\" rd /s /q \"{tempNetSetup}\" & " +
                $"if not exist \"{tempNetSetup}\" exit /b 0)";

            Process.Start(new ProcessStartInfo("cmd.exe", cleanupCmd)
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

    private bool IsProperlyInstalled()
    {
        if (!File.Exists(_installedExePath))
        {
            return false;
        }

        try
        {
            if (new FileInfo(_installedExePath).Length <= 0)
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        using RegistryKey? uninstallKey = Registry.CurrentUser.OpenSubKey(UninstallRegKey);
        if (uninstallKey is null)
        {
            return false;
        }

        string? uninstallString = uninstallKey.GetValue("UninstallString") as string;
        string? installLocation = uninstallKey.GetValue("InstallLocation") as string;
        if (string.IsNullOrWhiteSpace(uninstallString) || string.IsNullOrWhiteSpace(installLocation))
        {
            return false;
        }

        string expectedDir = Path.TrimEndingDirectorySeparator(_installDir.Trim());
        string actualDir = Path.TrimEndingDirectorySeparator(installLocation.Trim());
        return string.Equals(actualDir, expectedDir, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshInstalledState()
    {
        bool isInstalled = IsProperlyInstalled();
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
        bool launchAfter = LaunchAfterInstallCheck.IsChecked == true;

        SetBusy(true, "Extracting application package...", indeterminate: true);

        try
        {
            await Task.Run(() =>
            {
                bool wasProperlyInstalled = IsProperlyInstalled();
                TerminateRunningInstances();

                if (!wasProperlyInstalled)
                {
                    CleanupStaleInstallationArtifacts();
                }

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
                        description: AppDescription);
                }

                // Always register Start Menu shortcuts so Windows Search finds JexAi even without a Desktop shortcut
                Directory.CreateDirectory(_startMenuFolder);
                CreateShortcut(
                    _startMenuAppShortcutPath,
                    _installedExePath,
                    _installDir,
                    description: AppDescription);
                CreateShortcut(
                    _startMenuUninstallShortcutPath,
                    _installedExePath,
                    _installDir,
                    arguments: "--uninstall",
                    description: "Uninstall JexAi");

                WriteUninstallRegistryEntry(fileSizeBytes);
                WriteAppPathsRegistryEntry();
                NotifyShellAfterInstall();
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

                DeleteFileIfExists(_desktopShortcutPath);
                DeleteDirectoryWithRetry(_startMenuFolder);
                DeleteFileIfExists(_legacyStartMenuShortcutPath);

                Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKey, throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree(AppPathsRegKey, throwOnMissingSubKey: false);

                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppName);
                string tempNetApp = Path.Combine(Path.GetTempPath(), ".net", AppName);

                DeleteDirectoryWithRetry(cacheDir);
                DeleteDirectoryWithRetry(_installDir);
                DeleteDirectoryWithRetry(tempNetApp);

                VerifyUninstallClean(cacheDir, tempNetApp);
                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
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

    private void CleanupStaleInstallationArtifacts()
    {
        DeleteFileIfExists(_desktopShortcutPath);
        DeleteDirectoryWithRetry(_startMenuFolder);
        DeleteFileIfExists(_legacyStartMenuShortcutPath);
        DeleteFileIfExists(_installedExePath);

        Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(AppPathsRegKey, throwOnMissingSubKey: false);
    }

    private void VerifyUninstallClean(string cacheDir, string tempNetApp)
    {
        if (File.Exists(_desktopShortcutPath))
        {
            throw new IOException($"Leftover shortcut could not be removed: {_desktopShortcutPath}");
        }
        if (Directory.Exists(_startMenuFolder))
        {
            throw new IOException($"Leftover Start Menu folder could not be removed: {_startMenuFolder}");
        }
        if (File.Exists(_legacyStartMenuShortcutPath))
        {
            throw new IOException($"Leftover Start Menu shortcut could not be removed: {_legacyStartMenuShortcutPath}");
        }
        if (Directory.Exists(cacheDir))
        {
            throw new IOException($"Leftover application cache directory could not be removed: {cacheDir}");
        }
        if (Directory.Exists(_installDir))
        {
            throw new IOException($"Leftover installation directory could not be removed: {_installDir}");
        }
        if (Directory.Exists(tempNetApp))
        {
            throw new IOException($"Leftover runtime temp directory could not be removed: {tempNetApp}");
        }

        using RegistryKey? uninstallKey = Registry.CurrentUser.OpenSubKey(UninstallRegKey);
        if (uninstallKey is not null)
        {
            throw new IOException($"Leftover registry key could not be removed: HKCU\\{UninstallRegKey}");
        }

        using RegistryKey? appPathsKey = Registry.CurrentUser.OpenSubKey(AppPathsRegKey);
        if (appPathsKey is not null)
        {
            throw new IOException($"Leftover registry key could not be removed: HKCU\\{AppPathsRegKey}");
        }
    }

    private static void DeleteFileIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void DeleteDirectoryWithRetry(string path)
    {
        const int maxAttempts = 10;
        const int retryDelayMs = 250;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            try
            {
                Directory.Delete(path, recursive: true);
                if (!Directory.Exists(path))
                {
                    return;
                }
            }
            catch (Exception) when (attempt < maxAttempts)
            {
                // Transient file locks from Explorer, Windows Search, or exiting processes
            }

            Thread.Sleep(retryDelayMs);
        }

        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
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

        Exception? threadException = null;
        Thread staThread = new(() =>
        {
            try
            {
                CreateShortcutCore(shortcutPath, targetPath, workingDir, arguments, description);
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
        });
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        if (threadException is not null)
        {
            ExceptionDispatchInfo.Capture(threadException).Throw();
        }
    }

    private static void CreateShortcutCore(
        string shortcutPath,
        string targetPath,
        string workingDir,
        string? arguments,
        string? description)
    {
        IShellLinkW link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(targetPath);
            link.SetWorkingDirectory(workingDir);
            link.SetIconLocation(targetPath, 0);
            if (!string.IsNullOrWhiteSpace(arguments))
            {
                link.SetArguments(arguments);
            }
            if (!string.IsNullOrWhiteSpace(description))
            {
                link.SetDescription(description);
            }

            IPersistFile persistFile = (IPersistFile)link;
            persistFile.Save(shortcutPath, fRemember: true);
        }
        finally
        {
            if (Marshal.IsComObject(link))
            {
                Marshal.FinalReleaseComObject(link);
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

    private void WriteAppPathsRegistryEntry()
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(AppPathsRegKey);
        key.SetValue(string.Empty, _installedExePath);
        key.SetValue("Path", _installDir);
    }

    private void NotifyShellAfterInstall()
    {
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        SHChangeNotifyPath(SHCNE_UPDATEDIR, SHCNF_PATHW, _startMenuFolder, IntPtr.Zero);

        string programsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (!string.IsNullOrWhiteSpace(programsFolder))
        {
            SHChangeNotifyPath(SHCNE_UPDATEDIR, SHCNF_PATHW, programsFolder, IntPtr.Zero);
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("shell32.dll", EntryPoint = "SHChangeNotify", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotifyPath(
        uint wEventId,
        uint uFlags,
        [MarshalAs(UnmanagedType.LPWStr)] string dwItem1,
        IntPtr dwItem2);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
