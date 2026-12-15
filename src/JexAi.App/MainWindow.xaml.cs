using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JexAi.App.Models;
using JexAi.App.Reporting;
using JexAi.App.Services;
using JexAi.Core.Inference;
using JexAi.Core.Models;
using JexAi.Core.Rendering;
using Microsoft.Win32;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using ImageSharpImage = SixLabors.ImageSharp.Image;
using MediaColor = System.Windows.Media.Color;
using MediaPixelFormats = System.Windows.Media.PixelFormats;
using ShapeLine = System.Windows.Shapes.Line;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace JexAi.App;

public partial class MainWindow : Window
{
    private const string ModelFileName = "jexai_yolo11s.onnx";

    private static string ResolveModelPath()
    {
        string localModelPath = Path.Combine(AppContext.BaseDirectory, "models", ModelFileName);
        if (File.Exists(localModelPath))
        {
            return localModelPath;
        }

        Assembly assembly = Assembly.GetExecutingAssembly();
        using Stream? resourceStream = assembly.GetManifestResourceStream(ModelFileName);
        if (resourceStream is null)
        {
            return localModelPath;
        }

        string cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "JexAi",
            "models");
        Directory.CreateDirectory(cacheDir);
        string cachedModelPath = Path.Combine(cacheDir, ModelFileName);

        if (!File.Exists(cachedModelPath) || new FileInfo(cachedModelPath).Length != resourceStream.Length)
        {
            string tempPath = cachedModelPath + ".tmp";
            using (FileStream fs = File.Create(tempPath))
            {
                resourceStream.CopyTo(fs);
            }
            File.Move(tempPath, cachedModelPath, overwrite: true);
        }

        return cachedModelPath;
    }

    private readonly DefectAnnotator _annotator = new();
    private readonly BatchInspectionService _batchService = new();
    private readonly PdfReportGenerator _pdfGenerator = new();
    private readonly List<OverlayBoxVisual> _overlayBoxes = [];

    private AircraftDefectScanner? _scanner;
    private TiledDefectScanner? _tiledScanner;
    private Image<Rgb24>? _currentImage;
    private DefectSummary? _currentSummary;
    private string? _currentFilePath;
    private bool _lastUsedTiling;
    private int _lastTileCount = 1;
    private BatchInspectionReport? _currentBatchReport;
    private List<BatchItemViewModel> _allBatchItems = [];
    private BatchFilterMode _currentBatchFilter = BatchFilterMode.All;
    private CancellationTokenSource? _batchCts;
    private bool _isBusy;
    private bool _suppressBatchSelectionChanged;
    private bool _isDarkTheme = true;

    public MainWindow()
    {
        InitializeComponent();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        bool isMax = WindowState == WindowState.Maximized;
        RootWindowBorder.Padding = isMax ? new Thickness(7) : new Thickness(0);
        RootWindowBorder.CornerRadius = isMax ? new CornerRadius(0) : new CornerRadius(14);
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyTheme(!_isDarkTheme);
    }

    private void ApplyTheme(bool isDark)
    {
        _isDarkTheme = isDark;
        ResourceDictionary res = Application.Current.Resources;

        void SetBrush(string key, string hex) =>
            res[key] = CreateFrozenBrush((MediaColor)ColorConverter.ConvertFromString(hex));

        if (isDark)
        {
            SetBrush("AppBackgroundBrush", "#0C0C0E");
            SetBrush("CanvasBackdropBrush", "#09090B");
            SetBrush("SurfaceBrush", "#141416");
            SetBrush("SurfaceElevatedBrush", "#1C1C1F");
            SetBrush("CardBrush", "#18181B");
            SetBrush("InsetTileBrush", "#101012");
            SetBrush("BorderSubtleBrush", "#27272A");
            SetBrush("BorderStrongBrush", "#3F3F46");
            SetBrush("ListItemBorderBrush", "#27272A");
            SetBrush("TextPrimaryBrush", "#F4F4F5");
            SetBrush("TextSecondaryBrush", "#A1A1AA");
            SetBrush("TextMutedBrush", "#71717A");
            SetBrush("AccentBrush", "#E4E4E7");
            SetBrush("AccentSubtleBrush", "#1F1F23");
            SetBrush("BrandLogoBrush", "#F4F4F5");
            SetBrush("PrimaryButtonBrush", "#F4F4F5");
            SetBrush("PrimaryButtonForegroundBrush", "#0C0C0E");
            SetBrush("PrimaryButtonHoverBrush", "#FFFFFF");
            SetBrush("PrimaryButtonPressedBrush", "#D4D4D8");
            SetBrush("SecondaryButtonBrush", "#1C1C1F");
            SetBrush("SecondaryButtonHoverBrush", "#27272A");
            SetBrush("SecondaryButtonPressedBrush", "#323236");
            SetBrush("SecondaryButtonHoverBorderBrush", "#52525B");
            SetBrush("PassBackgroundBrush", "#112218");
            SetBrush("PassBorderBrush", "#22683F");
            SetBrush("PassForegroundBrush", "#86EFAC");
            SetBrush("AlertBackgroundBrush", "#251315");
            SetBrush("AlertBorderBrush", "#882D34");
            SetBrush("AlertForegroundBrush", "#FCA5A5");
            SetBrush("LoadingBackdropBrush", "#CC09090B");
            SetBrush("ListItemHoverBrush", "#202024");
            SetBrush("ListItemSelectedBrush", "#26262B");
            SetBrush("ListItemSelectedBorderBrush", "#E4E4E7");
            SetBrush("WindowControlHoverBrush", "#27272A");
            SetBrush("WindowControlPressedBrush", "#3F3F46");
            SetBrush("ScrollBarThumbBrush", "#3F3F46");
            SetBrush("ScrollBarThumbHoverBrush", "#52525B");
            res["PrecisionGridBrush"] = CreatePrecisionGridBrush("#09090B", "#1D1D21");

            ThemeIconPath.Data = (Geometry)FindResource("IconSun");
            ThemeToggleButton.ToolTip = "Switch to Light Theme";
        }
        else
        {
            SetBrush("AppBackgroundBrush", "#EAF0F8");
            SetBrush("CanvasBackdropBrush", "#E2EAF4");
            SetBrush("SurfaceBrush", "#FFFFFF");
            SetBrush("SurfaceElevatedBrush", "#EFF6FF");
            SetBrush("CardBrush", "#F4F7FC");
            SetBrush("InsetTileBrush", "#EBF1F9");
            SetBrush("BorderSubtleBrush", "#CBD5E1");
            SetBrush("BorderStrongBrush", "#94A3B8");
            SetBrush("ListItemBorderBrush", "#CBD5E1");
            SetBrush("TextPrimaryBrush", "#0F172A");
            SetBrush("TextSecondaryBrush", "#334155");
            SetBrush("TextMutedBrush", "#64748B");
            SetBrush("AccentBrush", "#1D4ED8");
            SetBrush("AccentSubtleBrush", "#DBEAFE");
            SetBrush("BrandLogoBrush", "#1D4ED8");
            SetBrush("PrimaryButtonBrush", "#1D4ED8");
            SetBrush("PrimaryButtonForegroundBrush", "#FFFFFF");
            SetBrush("PrimaryButtonHoverBrush", "#1E40AF");
            SetBrush("PrimaryButtonPressedBrush", "#1E3A8A");
            SetBrush("SecondaryButtonBrush", "#F8FAFC");
            SetBrush("SecondaryButtonHoverBrush", "#EFF6FF");
            SetBrush("SecondaryButtonPressedBrush", "#DBEAFE");
            SetBrush("SecondaryButtonHoverBorderBrush", "#3B82F6");
            SetBrush("PassBackgroundBrush", "#DCFCE7");
            SetBrush("PassBorderBrush", "#15803D");
            SetBrush("PassForegroundBrush", "#14532D");
            SetBrush("AlertBackgroundBrush", "#FEE2E2");
            SetBrush("AlertBorderBrush", "#DC2626");
            SetBrush("AlertForegroundBrush", "#991B1B");
            SetBrush("LoadingBackdropBrush", "#D9EAF0F8");
            SetBrush("ListItemHoverBrush", "#EFF6FF");
            SetBrush("ListItemSelectedBrush", "#DBEAFE");
            SetBrush("ListItemSelectedBorderBrush", "#1D4ED8");
            SetBrush("WindowControlHoverBrush", "#E2E8F0");
            SetBrush("WindowControlPressedBrush", "#CBD5E1");
            SetBrush("ScrollBarThumbBrush", "#94A3B8");
            SetBrush("ScrollBarThumbHoverBrush", "#2563EB");
            res["PrecisionGridBrush"] = CreatePrecisionGridBrush("#E4ECF6", "#B8C8DE");

            ThemeIconPath.Data = (Geometry)FindResource("IconMoon");
            ThemeToggleButton.ToolTip = "Switch to Dark Theme";
        }

        if (_currentSummary is not null)
        {
            ApplyStatusBadge(_currentSummary);
        }
    }

    private void ApplyStatusBadge(DefectSummary summary)
    {
        if (summary.HasDefects)
        {
            StatusBadgeBorder.Background = (Brush)FindResource("AlertBackgroundBrush");
            StatusBadgeBorder.BorderBrush = (Brush)FindResource("AlertBorderBrush");
            StatusDot.Fill = (Brush)FindResource("AlertBorderBrush");
            StatusBadgeText.Foreground = (Brush)FindResource("AlertForegroundBrush");
            StatusBadgeText.Text = summary.Status;
        }
        else
        {
            StatusBadgeBorder.Background = (Brush)FindResource("PassBackgroundBrush");
            StatusBadgeBorder.BorderBrush = (Brush)FindResource("PassBorderBrush");
            StatusDot.Fill = (Brush)FindResource("PassBorderBrush");
            StatusBadgeText.Foreground = (Brush)FindResource("PassForegroundBrush");
            StatusBadgeText.Text = summary.Status;
        }
    }

    private static DrawingBrush CreatePrecisionGridBrush(string bgHex, string dotHex)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(
            CreateFrozenBrush((MediaColor)ColorConverter.ConvertFromString(bgHex)),
            null,
            new RectangleGeometry(new WpfRect(0, 0, 24, 24))));
        group.Children.Add(new GeometryDrawing(
            CreateFrozenBrush((MediaColor)ColorConverter.ConvertFromString(dotHex)),
            null,
            new RectangleGeometry(new WpfRect(0, 0, 1.5, 1.5))));

        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new WpfRect(0, 0, 24, 24),
            ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);

        try
        {
            _batchCts?.Cancel();
        }
        catch
        {
            // Ignore cancellation errors during shutdown
        }
        finally
        {
            _batchCts?.Dispose();
            _batchCts = null;
        }

        _currentImage?.Dispose();
        _currentImage = null;

        _scanner?.Dispose();
        _scanner = null;
        _tiledScanner = null;
    }

    private async void LoadPhotoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Select Aircraft Surface Photo",
            Filter = "Image Files (*.jpg;*.jpeg;*.png;*.bmp;*.webp)|*.jpg;*.jpeg;*.png;*.bmp;*.webp|All Files (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await RunInspectionAsync(dialog.FileName, clearBatchMode: true);
    }

    private async void DeepScanToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _isBusy || _currentBatchReport is not null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_currentFilePath) || !File.Exists(_currentFilePath))
        {
            return;
        }

        await RunInspectionAsync(_currentFilePath, clearBatchMode: false);
    }

    private async void ScanFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Select Folder of Aircraft Surface Photos",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            return;
        }

        string folderPath = dialog.FolderName;
        IReadOnlyList<string> supportedFiles = BatchInspectionService.EnumerateSupportedImages(folderPath);
        if (supportedFiles.Count == 0)
        {
            MessageBox.Show(
                this,
                "No supported image files (.jpg, .jpeg, .png, .bmp, .webp) were found in the selected folder.",
                "No Images Found",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        _batchCts?.Dispose();
        _batchCts = new CancellationTokenSource();
        CancellationToken cancellationToken = _batchCts.Token;
        bool useDeepScan = DeepScanToggle.IsChecked == true;

        string initialMessage = _scanner is null
            ? "Loading AI model for batch inspection..."
            : $"Scanning folder (0/{supportedFiles.Count})...";

        SetBusy(true, initialMessage, isBatchScan: true, subMessage: $"0 / {supportedFiles.Count} images");

        var progress = new Progress<BatchScanProgress>(p =>
        {
            double pct = p.TotalCount > 0 ? (double)p.CompletedCount / p.TotalCount * 100.0 : 0.0;
            LoadingProgressBar.IsIndeterminate = false;
            LoadingProgressBar.Value = pct;
            LoadingMessageText.Text = $"Scanning folder ({p.CompletedCount}/{p.TotalCount})...";
            LoadingSubMessageText.Text = string.IsNullOrWhiteSpace(p.CurrentFileName)
                ? string.Empty
                : p.CurrentFileName;
            LoadingSubMessageText.Visibility = string.IsNullOrWhiteSpace(p.CurrentFileName)
                ? Visibility.Collapsed
                : Visibility.Visible;
        });

        try
        {
            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                _scanner ??= new AircraftDefectScanner(ResolveModelPath());
            }, cancellationToken);

            BatchInspectionReport report = await _batchService.ScanFolderAsync(
                folderPath,
                _scanner!,
                useDeepScan,
                progress,
                cancellationToken);

            if (report.Items.Count == 0)
            {
                MessageBox.Show(
                    this,
                    report.WasCancelled
                        ? "Batch scan was cancelled before any image completed."
                        : "No images were processed in the selected folder.",
                    "Batch Scan",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            _currentBatchReport = report;
            _allBatchItems = report.Items.Select(r => new BatchItemViewModel(r)).ToList();

            string cancelledLabel = report.WasCancelled ? " (Cancelled)" : string.Empty;
            string errorLabel = report.ErrorCount > 0 ? $" · {report.ErrorCount} err" : string.Empty;
            BatchSummaryText.Text =
                $"Batch{cancelledLabel}: {report.TotalImages} scanned · {report.InspectRequiredCount} issues · {report.PassCount} pass{errorLabel}";

            BatchBarBorder.Visibility = Visibility.Visible;
            _currentBatchFilter = BatchFilterMode.All;
            BatchFilterAllButton.IsChecked = true;
            RefreshBatchFilterList(preserveSelection: false);

            BatchItemViewModel? initialItem =
                _allBatchItems.FirstOrDefault(i => !i.IsError && i.HasDefects)
                ?? _allBatchItems.FirstOrDefault(i => !i.IsError)
                ?? _allBatchItems.FirstOrDefault();

            if (initialItem is not null)
            {
                _suppressBatchSelectionChanged = true;
                try
                {
                    BatchItemsListBox.SelectedItem = initialItem;
                    BatchItemsListBox.ScrollIntoView(initialItem);
                }
                finally
                {
                    _suppressBatchSelectionChanged = false;
                }

                await DisplayBatchItemAsync(initialItem);
            }
        }
        catch (OperationCanceledException)
        {
            MessageBox.Show(
                this,
                "Batch scan was cancelled before starting.",
                "Batch Scan Cancelled",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (FileNotFoundException ex)
        {
            MessageBox.Show(
                this,
                $"Required file not found:\n{ex.Message}\n\nPlease ensure models\\jexai_yolo11s.onnx exists in the application directory.",
                "File Not Found",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"An error occurred during batch folder inspection:\n{ex.Message}",
                "Batch Scan Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _batchCts?.Dispose();
            _batchCts = null;
            SetBusy(false);
        }
    }

    private void CancelScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (_batchCts is null || _batchCts.IsCancellationRequested)
        {
            return;
        }

        CancelScanButton.IsEnabled = false;
        LoadingMessageText.Text = "Cancelling after current image...";
        _batchCts.Cancel();
    }

    private void CloseBatchButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        ClearBatchViewState();
        UpdateActionButtonsState();
    }

    private void BatchFilterButton_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is not string modeTag)
        {
            return;
        }

        _currentBatchFilter = modeTag switch
        {
            "Issues" => BatchFilterMode.Issues,
            "Pass" => BatchFilterMode.Pass,
            _ => BatchFilterMode.All
        };

        RefreshBatchFilterList(preserveSelection: true);
    }

    private async void BatchItemsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressBatchSelectionChanged || _isBusy)
        {
            return;
        }

        if (BatchItemsListBox.SelectedItem is BatchItemViewModel item)
        {
            await DisplayBatchItemAsync(item);
        }
    }

    private async void ExportPdfButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        if (_currentBatchReport is not null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Export Batch PDF Inspection Report",
                Filter = "PDF Report (*.pdf)|*.pdf",
                FileName = $"JexAi_Batch_Report_{DateTime.Now:yyyyMMdd_HHmmss}.pdf",
                DefaultExt = ".pdf",
                AddExtension = true
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            SetBusy(true, "Generating batch PDF report...");

            try
            {
                BatchInspectionReport report = _currentBatchReport;
                string outputPath = dialog.FileName;

                await Task.Run(() => _pdfGenerator.GenerateBatchReport(outputPath, report, includePassImages: false));

                MessageBox.Show(
                    this,
                    $"Batch PDF inspection report saved successfully:\n{outputPath}",
                    "PDF Exported",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"An error occurred while generating the PDF report:\n{ex.Message}",
                    "PDF Export Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }

            return;
        }

        if (_currentImage is null || _currentSummary is null)
        {
            return;
        }

        string baseName = string.IsNullOrWhiteSpace(_currentFilePath)
            ? "jexai_inspection"
            : Path.GetFileNameWithoutExtension(_currentFilePath);

        var singleDialog = new SaveFileDialog
        {
            Title = "Export PDF Inspection Report",
            Filter = "PDF Report (*.pdf)|*.pdf",
            FileName = $"{baseName}_report.pdf",
            DefaultExt = ".pdf",
            AddExtension = true
        };

        if (singleDialog.ShowDialog(this) != true)
        {
            return;
        }

        SetBusy(true, "Generating PDF inspection report...");

        try
        {
            Image<Rgb24> sourceImage = _currentImage;
            DefectSummary summary = _currentSummary;
            string imagePath = _currentFilePath ?? baseName;
            string outputPath = singleDialog.FileName;
            bool deepScanUsed = _lastUsedTiling;
            int tileCount = _lastTileCount;

            await Task.Run(() => _pdfGenerator.GenerateSingleReport(
                outputPath,
                imagePath,
                sourceImage,
                summary,
                deepScanUsed,
                tileCount));

            MessageBox.Show(
                this,
                $"PDF inspection report saved successfully:\n{outputPath}",
                "PDF Exported",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"An error occurred while generating the PDF report:\n{ex.Message}",
                "PDF Export Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void SaveAnnotatedButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _currentImage is null || _currentSummary is null)
        {
            return;
        }

        string baseName = string.IsNullOrWhiteSpace(_currentFilePath)
            ? "jexai_inspection"
            : Path.GetFileNameWithoutExtension(_currentFilePath);

        var dialog = new SaveFileDialog
        {
            Title = "Save Annotated Image",
            Filter = "PNG Image (*.png)|*.png|JPEG Image (*.jpg;*.jpeg)|*.jpg;*.jpeg",
            FileName = $"{baseName}_annotated.png",
            DefaultExt = ".png",
            AddExtension = true
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        SetBusy(true, "Saving annotated image...");

        try
        {
            Image<Rgb24> sourceImage = _currentImage;
            IReadOnlyList<DetectionResult> detections = _currentSummary.Detections;
            string outputPath = dialog.FileName;

            await Task.Run(() =>
            {
                using Image<Rgb24> annotated = _annotator.Annotate(sourceImage, detections);
                annotated.Save(outputPath);
            });

            MessageBox.Show(
                this,
                $"Annotated image saved successfully:\n{outputPath}",
                "Saved",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"An error occurred while saving the image:\n{ex.Message}",
                "Save Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RunInspectionAsync(string filePath, bool clearBatchMode)
    {
        bool useDeepScan = DeepScanToggle.IsChecked == true;
        string loadingText = _scanner is null
            ? "Loading AI model and analyzing image..."
            : useDeepScan
                ? "Running SAHI tiled surface analysis..."
                : "Running surface defect analysis...";

        SetBusy(true, loadingText);

        try
        {
            var result = await Task.Run(() =>
            {
                _scanner ??= new AircraftDefectScanner(ResolveModelPath());

                Image<Rgb24> loadedImage = ImageSharpImage.Load<Rgb24>(filePath);
                try
                {
                    DefectSummary summary;
                    bool usedTiling = false;
                    int tileCount = 1;

                    if (useDeepScan)
                    {
                        _tiledScanner ??= new TiledDefectScanner(_scanner);
                        TiledScanResult tiled = _tiledScanner.DetectTiled(loadedImage);
                        summary = tiled.Summary;
                        usedTiling = tiled.UsedTiling;
                        tileCount = tiled.TileCount;
                    }
                    else
                    {
                        summary = _scanner.Detect(loadedImage);
                    }

                    BitmapSource bitmap = ConvertToBitmapSource(loadedImage);
                    return (Image: loadedImage, Summary: summary, Bitmap: bitmap, UsedTiling: usedTiling, TileCount: tileCount);
                }
                catch
                {
                    loadedImage.Dispose();
                    throw;
                }
            });

            if (clearBatchMode)
            {
                ClearBatchViewState();
            }

            _currentImage?.Dispose();
            _currentImage = result.Image;
            _currentSummary = result.Summary;
            _currentFilePath = filePath;
            _lastUsedTiling = result.UsedTiling;
            _lastTileCount = result.TileCount;

            ApplyInspectionResult(result.Bitmap, result.Summary, filePath, result.UsedTiling, result.TileCount);
        }
        catch (FileNotFoundException ex)
        {
            MessageBox.Show(
                this,
                $"Required file not found:\n{ex.Message}\n\nPlease ensure models\\jexai_yolo11s.onnx exists in the application directory.",
                "File Not Found",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch (UnknownImageFormatException)
        {
            MessageBox.Show(
                this,
                "The selected file is not a valid or supported image format.",
                "Invalid Image",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"An unexpected error occurred during inspection:\n{ex.Message}",
                "Inspection Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task DisplayBatchItemAsync(BatchItemViewModel item)
    {
        BatchImageResult result = item.Result;

        if (result.IsError || result.Summary is null)
        {
            _currentImage?.Dispose();
            _currentImage = null;
            _currentSummary = null;
            _currentFilePath = result.FilePath;
            _lastUsedTiling = false;
            _lastTileCount = 1;

            InspectionImage.Source = null;
            OverlayCanvas.Children.Clear();
            _overlayBoxes.Clear();
            ImageViewportPanel.Visibility = Visibility.Collapsed;
            EmptyStatePanel.Visibility = Visibility.Visible;

            FileInfoText.Text = $"{result.FileName}  •  Error";
            MetricsPanel.Visibility = Visibility.Collapsed;
            SummaryIdleCard.Visibility = Visibility.Visible;
            PassBannerCard.Visibility = Visibility.Collapsed;
            ClassCountsItemsControl.Visibility = Visibility.Collapsed;
            ClassCountsItemsControl.ItemsSource = null;
            DefectsListBox.ItemsSource = null;
            DefectListCountText.Text = "0 items";
            UpdateDetailCard(null);
            UpdateActionButtonsState();

            MessageBox.Show(
                this,
                $"Could not inspect {result.FileName}:\n{result.ErrorMessage}",
                "Image Inspection Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        try
        {
            string filePath = result.FilePath;
            var loaded = await Task.Run(() =>
            {
                Image<Rgb24> image = ImageSharpImage.Load<Rgb24>(filePath);
                try
                {
                    BitmapSource bitmap = ConvertToBitmapSource(image);
                    return (Image: image, Bitmap: bitmap);
                }
                catch
                {
                    image.Dispose();
                    throw;
                }
            });

            _currentImage?.Dispose();
            _currentImage = loaded.Image;
            _currentSummary = result.Summary;
            _currentFilePath = result.FilePath;
            _lastUsedTiling = result.UsedTiling;
            _lastTileCount = result.TileCount;

            ApplyInspectionResult(loaded.Bitmap, result.Summary, result.FilePath, result.UsedTiling, result.TileCount);
            UpdateActionButtonsState();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Could not display {result.FileName}:\n{ex.Message}",
                "Display Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void RefreshBatchFilterList(bool preserveSelection)
    {
        string? selectedPath = preserveSelection
            ? (BatchItemsListBox.SelectedItem as BatchItemViewModel)?.Result.FilePath ?? _currentFilePath
            : null;

        IEnumerable<BatchItemViewModel> filtered = _currentBatchFilter switch
        {
            BatchFilterMode.Issues => _allBatchItems.Where(i => !i.IsError && i.HasDefects),
            BatchFilterMode.Pass => _allBatchItems.Where(i => !i.IsError && !i.HasDefects),
            _ => _allBatchItems
        };

        var filteredList = filtered.ToList();

        _suppressBatchSelectionChanged = true;
        try
        {
            BatchItemsListBox.ItemsSource = filteredList;
            if (!string.IsNullOrEmpty(selectedPath))
            {
                BatchItemViewModel? match = filteredList.FirstOrDefault(
                    i => string.Equals(i.Result.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    BatchItemsListBox.SelectedItem = match;
                    BatchItemsListBox.ScrollIntoView(match);
                }
            }
        }
        finally
        {
            _suppressBatchSelectionChanged = false;
        }
    }

    private void ClearBatchViewState()
    {
        _currentBatchReport = null;
        _allBatchItems = [];
        BatchBarBorder.Visibility = Visibility.Collapsed;

        _suppressBatchSelectionChanged = true;
        try
        {
            BatchItemsListBox.ItemsSource = null;
        }
        finally
        {
            _suppressBatchSelectionChanged = false;
        }
    }

    private void ApplyInspectionResult(
        BitmapSource bitmap,
        DefectSummary summary,
        string filePath,
        bool usedTiling,
        int tileCount)
    {
        // Update image stage to exact pixel dimensions so overlay coordinates match 1:1
        EmptyStatePanel.Visibility = Visibility.Collapsed;
        ImageViewportPanel.Visibility = Visibility.Visible;

        ImageStageGrid.Width = bitmap.PixelWidth;
        ImageStageGrid.Height = bitmap.PixelHeight;
        InspectionImage.Source = bitmap;

        // Top bar info & metrics
        FileInfoText.Text = $"{Path.GetFileName(filePath)}  •  {bitmap.PixelWidth} × {bitmap.PixelHeight} px";
        MetricsPanel.Visibility = Visibility.Visible;
        TotalDefectsText.Text = summary.TotalDefects.ToString(CultureInfo.InvariantCulture);
        InferenceTimeText.Text = usedTiling
            ? $"{summary.InferenceTimeMs:F0} ms · SAHI ({tileCount})"
            : $"{summary.InferenceTimeMs:F0} ms";

        ApplyStatusBadge(summary);

        // Right sidebar summary (CountsByClass vs Pass state)
        SummaryIdleCard.Visibility = Visibility.Collapsed;
        if (summary.TotalDefects == 0)
        {
            PassBannerCard.Visibility = Visibility.Visible;
            ClassCountsItemsControl.Visibility = Visibility.Collapsed;
            ClassCountsItemsControl.ItemsSource = null;
        }
        else
        {
            PassBannerCard.Visibility = Visibility.Collapsed;
            ClassCountsItemsControl.Visibility = Visibility.Visible;
            ClassCountsItemsControl.ItemsSource = summary.CountsByClass
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => new ClassCountItem(
                    ClassName: kv.Key,
                    DisplayName: GetDisplayClassName(kv.Key),
                    Count: kv.Value,
                    ColorBrush: CreateFrozenBrush(GetColorForClassName(kv.Key))))
                .ToList();
        }

        // Populate defects list & clickable overlay boxes
        var items = summary.Detections
            .Select((detection, idx) => new DetectionListItem(
                Index: idx,
                Detection: detection,
                DisplayName: GetDisplayClassName(detection.ClassName),
                BaseColor: GetColorForClassId(detection.ClassId)))
            .ToList();

        DefectListCountText.Text = items.Count == 1 ? "1 item" : $"{items.Count} items";
        DefectsListBox.ItemsSource = items;
        DefectsListBox.SelectedIndex = -1;

        RenderOverlayBoxes(items, bitmap.PixelWidth, bitmap.PixelHeight);
        UpdateDetailCard(null);
    }

    private void RenderOverlayBoxes(IReadOnlyList<DetectionListItem> items, int imageWidth, int imageHeight)
    {
        OverlayCanvas.Children.Clear();
        _overlayBoxes.Clear();

        if (items.Count == 0 || imageWidth <= 0 || imageHeight <= 0)
        {
            return;
        }

        double scaleFactor = Math.Max(1.0, Math.Min(imageWidth, imageHeight) / 640.0);
        double baseThickness = 2.5 * scaleFactor;
        double connectorThickness = Math.Max(1.0, 1.4 * scaleFactor);
        double fontSize = 13.0 * scaleFactor;
        double labelPadH = 6.0 * scaleFactor;
        double labelPadV = 2.0 * scaleFactor;
        double gap = 3.0 * scaleFactor;
        double connectorThreshold = gap * 2.5;

        var labelFontFamily = new FontFamily("Segoe UI");
        var labelTypeface = new Typeface(labelFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var placedLabelRects = new List<WpfRect>(items.Count);

        // Place highest-confidence detections first so primary labels claim preferred positions
        var orderedItems = items
            .OrderByDescending(i => i.Detection.Confidence)
            .ThenBy(i => i.Index)
            .ToList();

        foreach (DetectionListItem item in orderedItems)
        {
            DetectionResult d = item.Detection;
            SolidColorBrush strokeBrush = item.ColorBrush;

            var boxRect = new WpfRect(
                d.X1,
                d.Y1,
                Math.Max(1.0, d.Width),
                Math.Max(1.0, d.Height));

            var boxBorder = new Border
            {
                Width = boxRect.Width,
                Height = boxRect.Height,
                BorderBrush = strokeBrush,
                BorderThickness = new Thickness(baseThickness),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                SnapsToDevicePixels = true
            };

            Canvas.SetLeft(boxBorder, boxRect.Left);
            Canvas.SetTop(boxBorder, boxRect.Top);
            Panel.SetZIndex(boxBorder, 10);

            string badgeContent = $"#{item.Index + 1} {item.DisplayName} {item.ConfidenceShortText}";
            var formatted = new FormattedText(
                badgeContent,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                labelTypeface,
                fontSize,
                Brushes.White,
                pixelsPerDip);

            double badgeWidth = Math.Ceiling(formatted.WidthIncludingTrailingWhitespace) + labelPadH * 2.0 + 2.0 * scaleFactor;
            double badgeHeight = Math.Ceiling(formatted.Height) + labelPadV * 2.0;

            WpfRect placedRect = FindNonOverlappingLabelRect(
                boxRect,
                badgeWidth,
                badgeHeight,
                imageWidth,
                imageHeight,
                baseThickness,
                gap,
                placedLabelRects);

            placedLabelRects.Add(placedRect);

            var labelText = new TextBlock
            {
                Text = badgeContent,
                Foreground = Brushes.White,
                FontFamily = labelFontFamily,
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold
            };

            var labelBadge = new Border
            {
                Background = strokeBrush,
                CornerRadius = new CornerRadius(3.0 * scaleFactor),
                Padding = new Thickness(labelPadH, labelPadV, labelPadH, labelPadV),
                Child = labelText,
                Cursor = Cursors.Hand
            };

            Canvas.SetLeft(labelBadge, placedRect.Left);
            Canvas.SetTop(labelBadge, placedRect.Top);
            Panel.SetZIndex(labelBadge, 20);

            ShapeLine? connectorLine = null;
            double edgeDistance = ComputeRectEdgeDistance(placedRect, boxRect);
            if (edgeDistance > connectorThreshold)
            {
                WpfPoint targetCorner = FindNearestBoxCorner(placedRect, boxRect);
                WpfPoint badgeAnchor = ClampPointToRect(targetCorner, placedRect);

                connectorLine = new ShapeLine
                {
                    X1 = badgeAnchor.X,
                    Y1 = badgeAnchor.Y,
                    X2 = targetCorner.X,
                    Y2 = targetCorner.Y,
                    Stroke = strokeBrush,
                    StrokeThickness = connectorThickness,
                    Opacity = 0.85,
                    IsHitTestVisible = false
                };

                Panel.SetZIndex(connectorLine, 15);
            }

            int capturedIndex = item.Index;
            MouseButtonEventHandler clickHandler = (_, args) =>
            {
                args.Handled = true;
                SelectDetection(capturedIndex);
            };

            boxBorder.MouseLeftButtonDown += clickHandler;
            labelBadge.MouseLeftButtonDown += clickHandler;

            OverlayCanvas.Children.Add(boxBorder);
            if (connectorLine is not null)
            {
                OverlayCanvas.Children.Add(connectorLine);
            }

            OverlayCanvas.Children.Add(labelBadge);

            _overlayBoxes.Add(new OverlayBoxVisual(boxBorder, labelBadge, connectorLine, item, baseThickness, connectorThickness));
        }
    }

    private static WpfRect FindNonOverlappingLabelRect(
        WpfRect boxRect,
        double badgeWidth,
        double badgeHeight,
        double imageWidth,
        double imageHeight,
        double baseThickness,
        double gap,
        IReadOnlyList<WpfRect> placedRects)
    {
        double stepY = badgeHeight + gap;
        double stepX = badgeWidth + gap;
        double collisionMargin = gap * 0.5;

        var candidates = new List<WpfRect>(48)
        {
            // (a) Above top-left
            ClampRectToImage(boxRect.Left, boxRect.Top - badgeHeight - gap, badgeWidth, badgeHeight, imageWidth, imageHeight),
            // (b) Below bottom-left
            ClampRectToImage(boxRect.Left, boxRect.Bottom + gap, badgeWidth, badgeHeight, imageWidth, imageHeight),
            // (c) Above top-right
            ClampRectToImage(boxRect.Right - badgeWidth, boxRect.Top - badgeHeight - gap, badgeWidth, badgeHeight, imageWidth, imageHeight),
            // (d) Below bottom-right
            ClampRectToImage(boxRect.Right - badgeWidth, boxRect.Bottom + gap, badgeWidth, badgeHeight, imageWidth, imageHeight),
            // (e) Inside top-left
            ClampRectToImage(boxRect.Left + baseThickness, boxRect.Top + baseThickness, badgeWidth, badgeHeight, imageWidth, imageHeight)
        };

        // (f) Vertical and horizontal nudges stepped by badge height/width + gap
        const int maxNudgeSteps = 8;
        for (int step = 1; step <= maxNudgeSteps; step++)
        {
            double dy = step * stepY;
            double dx = step * stepX;

            // Vertical nudges above/below left & right edges
            candidates.Add(ClampRectToImage(boxRect.Left, boxRect.Top - badgeHeight - gap - dy, badgeWidth, badgeHeight, imageWidth, imageHeight));
            candidates.Add(ClampRectToImage(boxRect.Left, boxRect.Bottom + gap + dy, badgeWidth, badgeHeight, imageWidth, imageHeight));
            candidates.Add(ClampRectToImage(boxRect.Right - badgeWidth, boxRect.Top - badgeHeight - gap - dy, badgeWidth, badgeHeight, imageWidth, imageHeight));
            candidates.Add(ClampRectToImage(boxRect.Right - badgeWidth, boxRect.Bottom + gap + dy, badgeWidth, badgeHeight, imageWidth, imageHeight));

            // Side placements stepped vertically
            candidates.Add(ClampRectToImage(boxRect.Right + gap, boxRect.Top + (step - 1) * stepY, badgeWidth, badgeHeight, imageWidth, imageHeight));
            candidates.Add(ClampRectToImage(boxRect.Left - badgeWidth - gap, boxRect.Top + (step - 1) * stepY, badgeWidth, badgeHeight, imageWidth, imageHeight));
            candidates.Add(ClampRectToImage(boxRect.Right + gap, boxRect.Top - step * stepY, badgeWidth, badgeHeight, imageWidth, imageHeight));
            candidates.Add(ClampRectToImage(boxRect.Left - badgeWidth - gap, boxRect.Top - step * stepY, badgeWidth, badgeHeight, imageWidth, imageHeight));

            // Horizontal nudges above/below
            candidates.Add(ClampRectToImage(boxRect.Left + dx, boxRect.Top - badgeHeight - gap, badgeWidth, badgeHeight, imageWidth, imageHeight));
            candidates.Add(ClampRectToImage(boxRect.Left - dx, boxRect.Top - badgeHeight - gap, badgeWidth, badgeHeight, imageWidth, imageHeight));
            candidates.Add(ClampRectToImage(boxRect.Left + dx, boxRect.Bottom + gap, badgeWidth, badgeHeight, imageWidth, imageHeight));
            candidates.Add(ClampRectToImage(boxRect.Left - dx, boxRect.Bottom + gap, badgeWidth, badgeHeight, imageWidth, imageHeight));
        }

        WpfRect bestRect = candidates[0];
        double bestOverlap = double.PositiveInfinity;
        double bestDistance = double.PositiveInfinity;

        foreach (WpfRect candidate in candidates)
        {
            double overlapWithMargin = ComputeTotalOverlapArea(candidate, placedRects, collisionMargin);
            if (overlapWithMargin <= 0.0)
            {
                return candidate;
            }

            double rawOverlap = ComputeTotalOverlapArea(candidate, placedRects, 0.0);
            double edgeDist = ComputeRectEdgeDistance(candidate, boxRect);

            if (rawOverlap < bestOverlap - 1e-3 ||
                (Math.Abs(rawOverlap - bestOverlap) <= 1e-3 && edgeDist < bestDistance))
            {
                bestOverlap = rawOverlap;
                bestDistance = edgeDist;
                bestRect = candidate;
            }
        }

        return bestRect;
    }

    private static WpfRect ClampRectToImage(
        double x,
        double y,
        double width,
        double height,
        double imageWidth,
        double imageHeight)
    {
        double clampedWidth = Math.Min(width, imageWidth);
        double clampedHeight = Math.Min(height, imageHeight);
        double clampedX = Math.Clamp(x, 0.0, Math.Max(0.0, imageWidth - clampedWidth));
        double clampedY = Math.Clamp(y, 0.0, Math.Max(0.0, imageHeight - clampedHeight));
        return new WpfRect(clampedX, clampedY, clampedWidth, clampedHeight);
    }

    private static double ComputeTotalOverlapArea(
        WpfRect candidate,
        IReadOnlyList<WpfRect> placedRects,
        double margin)
    {
        double totalArea = 0.0;
        double cLeft = candidate.Left - margin;
        double cTop = candidate.Top - margin;
        double cRight = candidate.Right + margin;
        double cBottom = candidate.Bottom + margin;

        for (int i = 0; i < placedRects.Count; i++)
        {
            WpfRect other = placedRects[i];
            double ix1 = Math.Max(cLeft, other.Left - margin);
            double iy1 = Math.Max(cTop, other.Top - margin);
            double ix2 = Math.Min(cRight, other.Right + margin);
            double iy2 = Math.Min(cBottom, other.Bottom + margin);

            if (ix2 > ix1 && iy2 > iy1)
            {
                totalArea += (ix2 - ix1) * (iy2 - iy1);
            }
        }

        return totalArea;
    }

    private static double ComputeRectEdgeDistance(WpfRect a, WpfRect b)
    {
        double dx = Math.Max(0.0, Math.Max(b.Left - a.Right, a.Left - b.Right));
        double dy = Math.Max(0.0, Math.Max(b.Top - a.Bottom, a.Top - b.Bottom));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static WpfPoint FindNearestBoxCorner(WpfRect badgeRect, WpfRect boxRect)
    {
        double badgeCenterX = badgeRect.Left + badgeRect.Width * 0.5;
        double badgeCenterY = badgeRect.Top + badgeRect.Height * 0.5;

        WpfPoint[] corners =
        [
            new WpfPoint(boxRect.Left, boxRect.Top),
            new WpfPoint(boxRect.Right, boxRect.Top),
            new WpfPoint(boxRect.Left, boxRect.Bottom),
            new WpfPoint(boxRect.Right, boxRect.Bottom)
        ];

        WpfPoint nearest = corners[0];
        double minDistSq = double.PositiveInfinity;

        foreach (WpfPoint corner in corners)
        {
            double dx = corner.X - badgeCenterX;
            double dy = corner.Y - badgeCenterY;
            double distSq = dx * dx + dy * dy;
            if (distSq < minDistSq)
            {
                minDistSq = distSq;
                nearest = corner;
            }
        }

        return nearest;
    }

    private static WpfPoint ClampPointToRect(WpfPoint point, WpfRect rect)
    {
        return new WpfPoint(
            Math.Clamp(point.X, rect.Left, rect.Right),
            Math.Clamp(point.Y, rect.Top, rect.Bottom));
    }

    private void SelectDetection(int index)
    {
        if (index < 0 || index >= DefectsListBox.Items.Count)
        {
            DefectsListBox.SelectedIndex = -1;
            return;
        }

        DefectsListBox.SelectedIndex = index;
        DefectsListBox.ScrollIntoView(DefectsListBox.SelectedItem);
    }

    private void DefectsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        int selectedIndex = DefectsListBox.SelectedIndex;
        UpdateOverlaySelection(selectedIndex);

        var selectedItem = DefectsListBox.SelectedItem as DetectionListItem;
        UpdateDetailCard(selectedItem);
    }

    private void OverlayCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        DefectsListBox.SelectedIndex = -1;
    }

    private void UpdateOverlaySelection(int selectedIndex)
    {
        foreach (OverlayBoxVisual visual in _overlayBoxes)
        {
            bool isSelected = visual.Item.Index == selectedIndex;
            MediaColor baseColor = visual.Item.BaseColor;

            if (isSelected)
            {
                visual.BoxBorder.BorderThickness = new Thickness(visual.BaseThickness * 1.85);
                visual.BoxBorder.Background = CreateFrozenBrush(MediaColor.FromArgb(65, baseColor.R, baseColor.G, baseColor.B));
                visual.BoxBorder.BorderBrush = Brushes.White;
                Panel.SetZIndex(visual.BoxBorder, 100);
                Panel.SetZIndex(visual.LabelBadge, 110);

                if (visual.ConnectorLine is not null)
                {
                    visual.ConnectorLine.Stroke = Brushes.White;
                    visual.ConnectorLine.StrokeThickness = visual.BaseConnectorThickness * 1.5;
                    visual.ConnectorLine.Opacity = 1.0;
                    Panel.SetZIndex(visual.ConnectorLine, 105);
                }
            }
            else
            {
                visual.BoxBorder.BorderThickness = new Thickness(visual.BaseThickness);
                visual.BoxBorder.Background = Brushes.Transparent;
                visual.BoxBorder.BorderBrush = visual.Item.ColorBrush;
                Panel.SetZIndex(visual.BoxBorder, 10);
                Panel.SetZIndex(visual.LabelBadge, 20);

                if (visual.ConnectorLine is not null)
                {
                    visual.ConnectorLine.Stroke = visual.Item.ColorBrush;
                    visual.ConnectorLine.StrokeThickness = visual.BaseConnectorThickness;
                    visual.ConnectorLine.Opacity = 0.85;
                    Panel.SetZIndex(visual.ConnectorLine, 15);
                }
            }
        }
    }

    private void UpdateDetailCard(DetectionListItem? item)
    {
        if (item is null)
        {
            DetailEmptyText.Visibility = Visibility.Visible;
            DetailContentPanel.Visibility = Visibility.Collapsed;
            return;
        }

        DetectionResult d = item.Detection;
        double confidencePercent = Math.Clamp(d.Confidence * 100.0, 0.0, 100.0);

        DetailEmptyText.Visibility = Visibility.Collapsed;
        DetailContentPanel.Visibility = Visibility.Visible;

        DetailColorDot.Fill = item.ColorBrush;
        DetailTypeText.Text = $"{item.DisplayName} ({d.ClassName})";

        DetailConfidenceText.Text = $"{confidencePercent.ToString("F1", CultureInfo.InvariantCulture)}%";
        DetailConfidenceBar.Value = confidencePercent;
        DetailConfidenceBar.Foreground = item.ColorBrush;

        DetailLocationText.Text = string.Format(
            CultureInfo.InvariantCulture,
            "({0:F0}, {1:F0}) → ({2:F0}, {3:F0})",
            d.X1, d.Y1, d.X2, d.Y2);

        DetailSizeText.Text = string.Format(
            CultureInfo.InvariantCulture,
            "{0:F0} × {1:F0} px  ({2:N0} px²)",
            d.Width, d.Height, d.Area);
    }

    private void SetBusy(bool isBusy, string? message = null, bool isBatchScan = false, string? subMessage = null)
    {
        _isBusy = isBusy;
        UpdateActionButtonsState();

        if (isBusy)
        {
            LoadingMessageText.Text = message ?? "Processing...";

            if (isBatchScan)
            {
                LoadingProgressBar.IsIndeterminate = false;
                LoadingProgressBar.Value = 0;
                LoadingSubMessageText.Text = subMessage ?? string.Empty;
                LoadingSubMessageText.Visibility = string.IsNullOrWhiteSpace(subMessage)
                    ? Visibility.Collapsed
                    : Visibility.Visible;
                CancelScanButton.IsEnabled = true;
                CancelScanButton.Visibility = Visibility.Visible;
            }
            else
            {
                LoadingProgressBar.IsIndeterminate = true;
                LoadingSubMessageText.Text = string.Empty;
                LoadingSubMessageText.Visibility = Visibility.Collapsed;
                CancelScanButton.Visibility = Visibility.Collapsed;
            }

            LoadingOverlay.Visibility = Visibility.Visible;
        }
        else
        {
            LoadingProgressBar.IsIndeterminate = true;
            LoadingSubMessageText.Text = string.Empty;
            LoadingSubMessageText.Visibility = Visibility.Collapsed;
            CancelScanButton.Visibility = Visibility.Collapsed;
            LoadingOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateActionButtonsState()
    {
        bool canInteract = !_isBusy;
        bool hasImageAndSummary = _currentImage is not null && _currentSummary is not null;
        bool canExportPdf = canInteract && (_currentBatchReport is not null || hasImageAndSummary);

        LoadPhotoButton.IsEnabled = canInteract;
        ScanFolderButton.IsEnabled = canInteract;
        DeepScanToggle.IsEnabled = canInteract;
        SaveAnnotatedButton.IsEnabled = canInteract && hasImageAndSummary;
        ExportPdfButton.IsEnabled = canExportPdf;
        BatchItemsListBox.IsEnabled = canInteract;
        BatchFilterAllButton.IsEnabled = canInteract;
        BatchFilterIssuesButton.IsEnabled = canInteract;
        BatchFilterPassButton.IsEnabled = canInteract;
        CloseBatchButton.IsEnabled = canInteract;
    }

    private static BitmapSource ConvertToBitmapSource(Image<Rgb24> image)
    {
        int width = image.Width;
        int height = image.Height;
        int stride = width * 3;
        byte[] pixelBytes = new byte[stride * height];
        image.CopyPixelDataTo(pixelBytes);

        BitmapSource bitmap = BitmapSource.Create(
            width,
            height,
            96.0,
            96.0,
            MediaPixelFormats.Rgb24,
            null,
            pixelBytes,
            stride);
        bitmap.Freeze();
        return bitmap;
    }

    private static MediaColor GetColorForClassId(int classId) => classId switch
    {
        0 => MediaColor.FromRgb(239, 68, 68),   // crack - Red
        1 => MediaColor.FromRgb(59, 130, 246),  // dent - Blue
        2 => MediaColor.FromRgb(34, 197, 94),   // missing-head - Green
        3 => MediaColor.FromRgb(249, 115, 22),  // paint-off - Orange
        4 => MediaColor.FromRgb(168, 85, 247),  // scratch - Purple
        _ => MediaColor.FromRgb(226, 232, 240)
    };

    private static MediaColor GetColorForClassName(string className) => className.ToLowerInvariant() switch
    {
        "crack" => GetColorForClassId(0),
        "dent" => GetColorForClassId(1),
        "missing-head" => GetColorForClassId(2),
        "paint-off" => GetColorForClassId(3),
        "scratch" => GetColorForClassId(4),
        _ => GetColorForClassId(-1)
    };

    private static string GetDisplayClassName(string className) => className.ToLowerInvariant() switch
    {
        "crack" => "Crack",
        "dent" => "Dent",
        "missing-head" => "Missing Head",
        "paint-off" => "Paint Off",
        "scratch" => "Scratch",
        _ => className
    };

    private static SolidColorBrush CreateFrozenBrush(MediaColor color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private sealed record ClassCountItem(
        string ClassName,
        string DisplayName,
        int Count,
        SolidColorBrush ColorBrush);

    private sealed class DetectionListItem
    {
        public DetectionListItem(int Index, DetectionResult Detection, string DisplayName, MediaColor BaseColor)
        {
            this.Index = Index;
            this.Detection = Detection;
            this.DisplayName = DisplayName;
            this.BaseColor = BaseColor;
            ColorBrush = CreateFrozenBrush(BaseColor);
        }

        public int Index { get; }
        public DetectionResult Detection { get; }
        public string DisplayName { get; }
        public MediaColor BaseColor { get; }
        public SolidColorBrush ColorBrush { get; }

        public string HeaderTitle => $"#{Index + 1}  {DisplayName}";
        public string Subtitle => $"{Detection.ClassName}  •  {Detection.Width:F0}×{Detection.Height:F0} px";
        public string ConfidenceShortText => $"{(Detection.Confidence * 100f).ToString("F1", CultureInfo.InvariantCulture)}%";
    }

    private enum BatchFilterMode
    {
        All,
        Issues,
        Pass
    }

    private sealed class BatchItemViewModel(BatchImageResult result)
    {
        public BatchImageResult Result { get; } = result;
        public string FileName => Result.FileName;
        public string FilePath => Result.FilePath;
        public bool IsError => Result.IsError;
        public bool HasDefects => Result.HasDefects;

        public string MetaLine => Result.IsError
            ? "Load error"
            : Result.UsedTiling
                ? $"{Result.ImageWidth}×{Result.ImageHeight} · SAHI"
                : $"{Result.ImageWidth}×{Result.ImageHeight}";

        public string BadgeText => Result.IsError
            ? "Err"
            : Result.TotalDefects > 0
                ? Result.TotalDefects.ToString(CultureInfo.InvariantCulture)
                : "Pass";
    }

    private sealed record OverlayBoxVisual(
        Border BoxBorder,
        Border LabelBadge,
        ShapeLine? ConnectorLine,
        DetectionListItem Item,
        double BaseThickness,
        double BaseConnectorThickness);
}
