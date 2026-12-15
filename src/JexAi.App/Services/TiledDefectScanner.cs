using System.Diagnostics;
using JexAi.App.Models;
using JexAi.Core.Inference;
using JexAi.Core.Models;
using JexAi.Core.Postprocessing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace JexAi.App.Services;

public sealed class TiledDefectScanner(AircraftDefectScanner scanner)
{
    private readonly AircraftDefectScanner _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));

    public TiledScanResult DetectTiled(
        Image<Rgb24> image,
        TiledScanOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        cancellationToken.ThrowIfCancellationRequested();

        TiledScanOptions opts = options ?? new TiledScanOptions();

        if (Math.Max(image.Width, image.Height) < opts.MinDimensionForTiling)
        {
            DefectSummary directSummary = _scanner.Detect(image, opts.ConfidenceThreshold, opts.IouThreshold);
            return new TiledScanResult(directSummary, UsedTiling: false, TileCount: 1);
        }

        var sw = Stopwatch.StartNew();
        var allCandidates = new List<DetectionResult>();
        int totalPasses = 0;

        if (opts.IncludeFullImagePass)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DefectSummary fullSummary = _scanner.Detect(image, opts.ConfidenceThreshold, opts.IouThreshold);
            allCandidates.AddRange(fullSummary.Detections);
            totalPasses++;
        }

        int tileSize = Math.Max(1, opts.TileSize);
        float overlapRatio = Math.Clamp(opts.OverlapRatio, 0f, 0.95f);
        int step = Math.Max(1, (int)(tileSize * (1f - overlapRatio)));
        int tileW = Math.Min(tileSize, image.Width);
        int tileH = Math.Min(tileSize, image.Height);

        List<int> xStarts = GenerateAxisStarts(image.Width, tileW, step);
        List<int> yStarts = GenerateAxisStarts(image.Height, tileH, step);

        foreach (int oy in yStarts)
        {
            foreach (int ox in xStarts)
            {
                cancellationToken.ThrowIfCancellationRequested();

                using Image<Rgb24> tile = image.Clone(ctx => ctx.Crop(new Rectangle(ox, oy, tileW, tileH)));
                DefectSummary tileSummary = _scanner.Detect(tile, opts.ConfidenceThreshold, opts.IouThreshold);
                totalPasses++;

                foreach (DetectionResult det in tileSummary.Detections)
                {
                    float x1 = Math.Clamp(det.X1 + ox, 0f, image.Width);
                    float y1 = Math.Clamp(det.Y1 + oy, 0f, image.Height);
                    float x2 = Math.Clamp(det.X2 + ox, 0f, image.Width);
                    float y2 = Math.Clamp(det.Y2 + oy, 0f, image.Height);

                    if (x2 > x1 && y2 > y1)
                    {
                        allCandidates.Add(det with { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 });
                    }
                }
            }
        }

        List<DetectionResult> nmsDetections = new YoloPostProcessor().ApplyNms(allCandidates, opts.IouThreshold);
        List<DetectionResult> finalDetections = ApplyContainmentFilter(nmsDetections, opts.ContainmentThreshold);

        sw.Stop();
        DefectSummary mergedSummary = DefectSummary.Create(finalDetections, sw.Elapsed.TotalMilliseconds);
        return new TiledScanResult(mergedSummary, UsedTiling: true, TileCount: totalPasses);
    }

    private static List<int> GenerateAxisStarts(int imageLength, int tileLength, int step)
    {
        var starts = new List<int>();
        int maxStart = Math.Max(0, imageLength - tileLength);

        for (int pos = 0; pos < maxStart; pos += step)
        {
            starts.Add(pos);
        }

        if (starts.Count == 0 || starts[^1] != maxStart)
        {
            starts.Add(maxStart);
        }

        return starts;
    }

    private static List<DetectionResult> ApplyContainmentFilter(
        IReadOnlyList<DetectionResult> detections,
        float containmentThreshold)
    {
        var sorted = detections.OrderByDescending(d => d.Confidence).ToList();
        var kept = new List<DetectionResult>(sorted.Count);

        foreach (DetectionResult candidate in sorted)
        {
            bool suppressed = false;
            foreach (DetectionResult existing in kept)
            {
                if (candidate.ClassId != existing.ClassId)
                {
                    continue;
                }

                float minArea = Math.Min(candidate.Area, existing.Area);
                if (minArea <= 0f)
                {
                    continue;
                }

                float intersection = CalculateIntersectionArea(candidate, existing);
                if (intersection / minArea >= containmentThreshold)
                {
                    suppressed = true;
                    break;
                }
            }

            if (!suppressed)
            {
                kept.Add(candidate);
            }
        }

        return kept;
    }

    private static float CalculateIntersectionArea(DetectionResult a, DetectionResult b)
    {
        float interX1 = Math.Max(a.X1, b.X1);
        float interY1 = Math.Max(a.Y1, b.Y1);
        float interX2 = Math.Min(a.X2, b.X2);
        float interY2 = Math.Min(a.Y2, b.Y2);
        float interW = Math.Max(0f, interX2 - interX1);
        float interH = Math.Max(0f, interY2 - interY1);
        return interW * interH;
    }
}
