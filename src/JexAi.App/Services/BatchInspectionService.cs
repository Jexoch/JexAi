using System.Diagnostics;
using System.IO;
using JexAi.App.Models;
using JexAi.Core.Inference;
using JexAi.Core.Models;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace JexAi.App.Services;

public sealed class BatchInspectionService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
     {
        ".jpg",
        ".jpeg",
        ".png",
        ".bmp",
        ".webp"
    };

    public static IReadOnlyList<string> EnumerateSupportedImages(string folderPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException($"Inspection folder not found: {folderPath}");
        }

        return Directory.EnumerateFiles(folderPath, "*", SearchOption.TopDirectoryOnly)
            .Where(path => SupportedExtensions.Contains(Path.GetExtension(path)))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public Task<BatchInspectionReport> ScanFolderAsync(
        string folderPath,
        AircraftDefectScanner scanner,
        bool useDeepScan,
        IProgress<BatchScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        ArgumentNullException.ThrowIfNull(scanner);

        return Task.Run(() =>
        {
            IReadOnlyList<string> files = EnumerateSupportedImages(folderPath);
            TiledDefectScanner? tiledScanner = useDeepScan ? new TiledDefectScanner(scanner) : null;
            var sw = Stopwatch.StartNew();
            var items = new List<BatchImageResult>(files.Count);
            bool wasCancelled = false;

            foreach (string filePath in files)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                string fileName = Path.GetFileName(filePath);
                BatchImageResult item;

                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using Image<Rgb24> image = Image.Load<Rgb24>(filePath);

                    if (tiledScanner is not null)
                    {
                        TiledScanResult tiledResult = tiledScanner.DetectTiled(image, cancellationToken: cancellationToken);
                        item = new BatchImageResult(
                            filePath,
                            fileName,
                            image.Width,
                            image.Height,
                            tiledResult.Summary,
                            tiledResult.UsedTiling,
                            tiledResult.TileCount,
                            ErrorMessage: null);
                    }
                    else
                    {
                        DefectSummary summary = scanner.Detect(image);
                        item = new BatchImageResult(
                            filePath,
                            fileName,
                            image.Width,
                            image.Height,
                            summary,
                            UsedTiling: false,
                            TileCount: 1,
                            ErrorMessage: null);
                    }
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    item = new BatchImageResult(
                        filePath,
                        fileName,
                        ImageWidth: 0,
                        ImageHeight: 0,
                        Summary: null,
                        UsedTiling: false,
                        TileCount: 0,
                        ErrorMessage: ex.Message);
                }

                items.Add(item);
                progress?.Report(new BatchScanProgress(items.Count, files.Count, fileName, item));
            }

            sw.Stop();
            return new BatchInspectionReport(
                folderPath,
                DateTime.Now,
                useDeepScan,
                sw.Elapsed.TotalMilliseconds,
                items,
                wasCancelled);
        });
    }
}
