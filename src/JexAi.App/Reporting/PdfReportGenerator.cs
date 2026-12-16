using System.Globalization;
using System.IO;
using JexAi.App.Models;
using JexAi.Core.Models;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using ImageSharpImage = SixLabors.ImageSharp.Image;
using PdfXRect = PdfSharp.Drawing.XRect;

namespace JexAi.App.Reporting;

public sealed class PdfReportGenerator
{
    private const double PageMargin = 36.0;
    private const double HeaderBarHeight = 52.0;
    private const double FooterHeight = 32.0;
    private const int MaxEmbeddedImageWidthPx = 1400;
    private const int JpegQuality = 88;
    private const string AcademicDisclaimer =
        "Academic engineering inspection report (JexAi v2.1.1). Automated detections are advisory and require certified visual verification.";

    private static readonly object FontResolverLock = new();

    private static readonly XColor ColorHeaderBg = XColor.FromArgb(0x11, 0x11, 0x14);
    private static readonly XColor ColorTextPrimary = XColor.FromArgb(0x18, 0x18, 0x1B);
    private static readonly XColor ColorTextSecondary = XColor.FromArgb(0x52, 0x52, 0x5B);
    private static readonly XColor ColorTextMuted = XColor.FromArgb(0x71, 0x71, 0x7A);
    private static readonly XColor ColorBorder = XColor.FromArgb(0xE4, 0xE4, 0xE7);
    private static readonly XColor ColorSurfaceMuted = XColor.FromArgb(0xF4, 0xF4, 0xF5);
    private static readonly XColor ColorAlert = XColor.FromArgb(0xDC, 0x26, 0x26);
    private static readonly XColor ColorAlertTint = XColor.FromArgb(0xFE, 0xF2, 0xF2);
    private static readonly XColor ColorPass = XColor.FromArgb(0x15, 0x80, 0x3D);
    private static readonly XColor ColorPassTint = XColor.FromArgb(0xF0, 0xFD, 0xF4);

    private readonly AnnotatedImageRenderer _annotator = new();

    public PdfReportGenerator()
    {
        EnsureFontResolverRegistered();
    }

    public void GenerateSingleReport(
        string outputPdfPath,
        string imagePath,
        SixLabors.ImageSharp.Image<Rgb24> sourceImage,
        DefectSummary summary,
        bool deepScanUsed,
        int tileCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(sourceImage);
        ArgumentNullException.ThrowIfNull(summary);

        EnsureFontResolverRegistered();
        EnsureOutputDirectory(outputPdfPath);

        var streamsToDispose = new List<MemoryStream>();
        var imagesToDispose = new List<XImage>();

        try
        {
            using var document = new PdfDocument();
            document.Info.Title = $"JexAi Inspection Report — {Path.GetFileName(imagePath)}";
            document.Info.Creator = "JexAi v2.1.1";

            RenderSingleImagePages(
                document,
                imagePath,
                sourceImage,
                summary,
                deepScanUsed,
                tileCount,
                headerTitle: "JexAi v2.1.1 — Aircraft Surface Inspection Report",
                streamsToDispose,
                imagesToDispose);

            DrawPageFooters(document);
            document.Save(outputPdfPath);
        }
        finally
        {
            DisposeTrackedResources(imagesToDispose, streamsToDispose);
        }
    }

    public void GenerateBatchReport(
        string outputPdfPath,
        BatchInspectionReport batchReport,
        bool includePassImages = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        ArgumentNullException.ThrowIfNull(batchReport);

        EnsureFontResolverRegistered();
        EnsureOutputDirectory(outputPdfPath);

        var streamsToDispose = new List<MemoryStream>();
        var imagesToDispose = new List<XImage>();

        try
        {
            using var document = new PdfDocument();
            document.Info.Title = $"JexAi Batch Inspection Report — {Path.GetFileName(batchReport.FolderPath)}";
            document.Info.Creator = "JexAi v2.1.1";

            RenderBatchExecutiveSummaryPages(document, batchReport);

            IEnumerable<BatchImageResult> detailItems = includePassImages
                ? batchReport.Items.Where(i => !i.IsError)
                : batchReport.Items.Where(i => !i.IsError && i.HasDefects);

            foreach (BatchImageResult item in detailItems)
            {
                if (item.Summary is null)
                {
                    continue;
                }

                try
                {
                    using SixLabors.ImageSharp.Image<Rgb24> sourceImage = ImageSharpImage.Load<Rgb24>(item.FilePath);
                    RenderSingleImagePages(
                        document,
                        item.FilePath,
                        sourceImage,
                        item.Summary,
                        item.UsedTiling,
                        item.TileCount,
                        headerTitle: "JexAi v2.1.1 — Batch Image Inspection Detail",
                        streamsToDispose,
                        imagesToDispose);
                }
                catch (Exception ex)
                {
                    RenderMissingImageDetailPage(document, item, ex.Message);
                }
            }

            DrawPageFooters(document);
            document.Save(outputPdfPath);
        }
        finally
        {
            DisposeTrackedResources(imagesToDispose, streamsToDispose);
        }
    }

    private void RenderSingleImagePages(
        PdfDocument document,
        string imagePath,
        SixLabors.ImageSharp.Image<Rgb24> sourceImage,
        DefectSummary summary,
        bool deepScanUsed,
        int tileCount,
        string headerTitle,
        List<MemoryStream> streamsToDispose,
        List<XImage> imagesToDispose)
    {
        PdfPage page = CreateA4Page(document);
        XGraphics gfx = XGraphics.FromPdfPage(page);
        double contentWidth = page.Width.Point - (2 * PageMargin);
        double maxY = page.Height.Point - PageMargin - FooterHeight;

        try
        {
            double y = DrawHeaderBar(gfx, page.Width.Point, headerTitle, DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            y += 14;

            // Metadata block
            string fileName = Path.GetFileName(imagePath);
            string scanModeText = deepScanUsed
                ? $"Deep Scan (SAHI · {tileCount} passes)"
                : "Standard (Single Pass)";

            y = DrawMetadataGrid(
                gfx,
                PageMargin,
                y,
                contentWidth,
                new (string Label, string Value)[]
                {
                    ("File", fileName),
                    ("Resolution", $"{sourceImage.Width} × {sourceImage.Height} px"),
                    ("Timestamp", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                    ("Scan Mode", scanModeText),
                    ("Thresholds", "conf 0.35 / iou 0.45"),
                    ("Source Path", imagePath)
                });
            y += 12;

            // Status & summary KPI row
            y = DrawSingleStatusAndKpis(gfx, PageMargin, y, contentWidth, summary);
            y += 14;

            // Framed annotated image
            XImage annotatedImage = CreateAnnotatedPdfImage(sourceImage, summary.Detections, streamsToDispose, imagesToDispose);
            double maxImageBoxHeight = Math.Min(310.0, maxY - y - 90.0);
            if (maxImageBoxHeight < 160.0)
            {
                maxImageBoxHeight = 200.0;
            }

            y = DrawFramedImage(gfx, annotatedImage, PageMargin, y, contentWidth, maxImageBoxHeight);
            y += 14;

            // Defect table
            if (summary.Detections.Count == 0)
            {
                if (y + 34 > maxY)
                {
                    gfx.Dispose();
                    page = CreateA4Page(document);
                    gfx = XGraphics.FromPdfPage(page);
                    y = DrawContinuationHeader(gfx, page.Width.Point, headerTitle, fileName);
                }

                DrawEmptyNoticeBox(gfx, PageMargin, y, contentWidth, "No surface defects detected above confidence threshold (0.35).");
            }
            else
            {
                DrawPaginatedDefectTable(
                    document,
                    ref page,
                    ref gfx,
                    PageMargin,
                    y,
                    contentWidth,
                    maxY,
                    headerTitle,
                    fileName,
                    summary.Detections);
            }
        }
        finally
        {
            gfx.Dispose();
        }
    }

    private static void RenderBatchExecutiveSummaryPages(PdfDocument document, BatchInspectionReport report)
    {
        PdfPage page = CreateA4Page(document);
        XGraphics gfx = XGraphics.FromPdfPage(page);
        double contentWidth = page.Width.Point - (2 * PageMargin);
        double maxY = page.Height.Point - PageMargin - FooterHeight;
        const string headerTitle = "JexAi v2.1.1 — Batch Inspection Summary";
        string timestampText = report.GeneratedAtLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        try
        {
            double y = DrawHeaderBar(gfx, page.Width.Point, headerTitle, timestampText);
            y += 14;

            string modeText = report.DeepScanEnabled ? "Deep Scan (SAHI)" : "Standard (Single Pass)";
            if (report.WasCancelled)
            {
                modeText += " · Cancelled (Partial)";
            }

            string elapsedText = report.TotalElapsedMs >= 1000.0
                ? $"{report.TotalElapsedMs / 1000.0:F2} s"
                : $"{report.TotalElapsedMs:F0} ms";

            y = DrawMetadataGrid(
                gfx,
                PageMargin,
                y,
                contentWidth,
                new (string Label, string Value)[]
                {
                    ("Folder", report.FolderPath),
                    ("Generated", timestampText),
                    ("Scan Mode", modeText),
                    ("Elapsed Time", elapsedText),
                    ("Thresholds", "conf 0.35 / iou 0.45"),
                    ("Errors", report.ErrorCount.ToString(CultureInfo.InvariantCulture))
                });
            y += 12;

            // 4 KPI cards: Scanned / Inspect Required / Pass / Total Defects
            y = DrawBatchKpiCards(gfx, PageMargin, y, contentWidth, report);
            y += 16;

            // Class breakdown table
            y = DrawSectionTitle(gfx, PageMargin, y, "Defect Breakdown by Class");
            y += 4;
            y = DrawClassBreakdownTable(gfx, PageMargin, y, contentWidth, report.CountsByClass, report.TotalDefects);
            y += 16;

            // File index table (paginated)
            y = DrawSectionTitle(gfx, PageMargin, y, "Inspected File Index");
            y += 4;
            DrawPaginatedBatchFileTable(
                document,
                ref page,
                ref gfx,
                PageMargin,
                y,
                contentWidth,
                maxY,
                headerTitle,
                report.Items);
        }
        finally
        {
            gfx.Dispose();
        }
    }

    private static void RenderMissingImageDetailPage(PdfDocument document, BatchImageResult item, string errorMessage)
    {
        PdfPage page = CreateA4Page(document);
        using XGraphics gfx = XGraphics.FromPdfPage(page);
        double contentWidth = page.Width.Point - (2 * PageMargin);

        double y = DrawHeaderBar(
            gfx,
            page.Width.Point,
            "JexAi v2.1.1 — Batch Image Inspection Detail",
            DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        y += 14;

        y = DrawMetadataGrid(
            gfx,
            PageMargin,
            y,
            contentWidth,
            new (string Label, string Value)[]
            {
                ("File", item.FileName),
                ("Resolution", $"{item.ImageWidth} × {item.ImageHeight} px"),
                ("Status", item.Status),
                ("Source Path", item.FilePath)
            });
        y += 12;

        DrawEmptyNoticeBox(gfx, PageMargin, y, contentWidth, $"Unable to load source image for PDF annotation: {errorMessage}");
    }

    private XImage CreateAnnotatedPdfImage(
        SixLabors.ImageSharp.Image<Rgb24> sourceImage,
        IReadOnlyList<DetectionResult> detections,
        List<MemoryStream> streamsToDispose,
        List<XImage> imagesToDispose)
    {
        using SixLabors.ImageSharp.Image<Rgb24> annotated = _annotator.Annotate(sourceImage, detections);

        if (annotated.Width > MaxEmbeddedImageWidthPx)
        {
            int targetHeight = Math.Max(1, (int)Math.Round(annotated.Height * ((double)MaxEmbeddedImageWidthPx / annotated.Width)));
            annotated.Mutate(ctx => ctx.Resize(MaxEmbeddedImageWidthPx, targetHeight));
        }

        var ms = new MemoryStream();
        annotated.Save(ms, new JpegEncoder { Quality = JpegQuality });
        ms.Position = 0;

        streamsToDispose.Add(ms);
        XImage xImage = XImage.FromStream(ms);
        imagesToDispose.Add(xImage);
        return xImage;
    }

    private static PdfPage CreateA4Page(PdfDocument document)
    {
        PdfPage page = document.AddPage();
        page.Size = PageSize.A4;
        page.Orientation = PageOrientation.Portrait;
        return page;
    }

    private static double DrawHeaderBar(XGraphics gfx, double pageWidth, string title, string rightSubtitle)
    {
        gfx.DrawRectangle(new XSolidBrush(ColorHeaderBg), new PdfXRect(0, 0, pageWidth, HeaderBarHeight));

        var titleFont = new XFont("Segoe UI", 13, XFontStyleEx.Bold);
        var subFont = new XFont("Consolas", 8.5, XFontStyleEx.Regular);

        string truncatedTitle = TruncateToWidth(gfx, title, titleFont, pageWidth - (2 * PageMargin) - 134);
        string truncatedSubtitle = TruncateToWidth(gfx, rightSubtitle, subFont, 126);

        gfx.DrawString(
            truncatedTitle,
            titleFont,
            XBrushes.White,
            new PdfXRect(PageMargin, 0, pageWidth - (2 * PageMargin) - 134, HeaderBarHeight),
            XStringFormats.CenterLeft);

        gfx.DrawString(
            truncatedSubtitle,
            subFont,
            new XSolidBrush(XColor.FromArgb(0xD4, 0xD4, 0xD8)),
            new PdfXRect(pageWidth - PageMargin - 126, 0, 126, HeaderBarHeight),
            XStringFormats.CenterRight);

        return HeaderBarHeight;
    }

    private static double DrawContinuationHeader(XGraphics gfx, double pageWidth, string title, string contextLabel)
    {
        double y = DrawHeaderBar(gfx, pageWidth, title, contextLabel);
        return y + 14;
    }

    private static double DrawMetadataGrid(
        XGraphics gfx,
        double x,
        double y,
        double width,
        IReadOnlyList<(string Label, string Value)> pairs)
    {
        const double rowHeight = 20.0;
        int rows = (pairs.Count + 1) / 2;
        double totalHeight = rows * rowHeight + 8;

        var boxRect = new PdfXRect(x, y, width, totalHeight);
        gfx.DrawRectangle(new XPen(ColorBorder, 0.75), new XSolidBrush(ColorSurfaceMuted), boxRect);

        var labelFont = new XFont("Segoe UI", 8.0, XFontStyleEx.Bold);
        var valueFont = new XFont("Consolas", 8.0, XFontStyleEx.Regular);
        double colWidth = width / 2.0;

        for (int i = 0; i < pairs.Count; i++)
        {
            int row = i / 2;
            int col = i % 2;
            double cellX = x + (col * colWidth) + 10;
            double cellY = y + 4 + (row * rowHeight);
            double valueWidth = colWidth - 88;

            gfx.DrawString(
                pairs[i].Label.ToUpperInvariant(),
                labelFont,
                new XSolidBrush(ColorTextMuted),
                new PdfXRect(cellX, cellY, 72, rowHeight),
                XStringFormats.CenterLeft);

            string truncated = TruncateToWidth(gfx, pairs[i].Value, valueFont, valueWidth);
            gfx.DrawString(
                truncated,
                valueFont,
                new XSolidBrush(ColorTextPrimary),
                new PdfXRect(cellX + 74, cellY, valueWidth, rowHeight),
                XStringFormats.CenterLeft);
        }

        return y + totalHeight;
    }

    private static double DrawSingleStatusAndKpis(
        XGraphics gfx,
        double x,
        double y,
        double width,
        DefectSummary summary)
    {
        const double height = 46.0;
        const double gap = 8.0;
        double cardWidth = (width - (3 * gap)) / 4.0;

        bool hasDefects = summary.HasDefects;
        XColor statusColor = hasDefects ? ColorAlert : ColorPass;
        XColor statusBg = hasDefects ? ColorAlertTint : ColorPassTint;

        DrawKpiCard(gfx, x, y, cardWidth, height, "STATUS", summary.Status.ToUpperInvariant(), statusColor, statusBg);
        DrawKpiCard(gfx, x + cardWidth + gap, y, cardWidth, height, "TOTAL DEFECTS", summary.TotalDefects.ToString(CultureInfo.InvariantCulture), ColorTextPrimary, XColors.White);
        DrawKpiCard(gfx, x + ((cardWidth + gap) * 2), y, cardWidth, height, "DEFECT CLASSES", summary.CountsByClass.Count.ToString(CultureInfo.InvariantCulture), ColorTextPrimary, XColors.White);
        DrawKpiCard(gfx, x + ((cardWidth + gap) * 3), y, cardWidth, height, "INFERENCE TIME", $"{summary.InferenceTimeMs:F0} ms", ColorTextPrimary, XColors.White);

        return y + height;
    }

    private static double DrawBatchKpiCards(
        XGraphics gfx,
        double x,
        double y,
        double width,
        BatchInspectionReport report)
    {
        const double height = 48.0;
        const double gap = 8.0;
        double cardWidth = (width - (3 * gap)) / 4.0;

        DrawKpiCard(gfx, x, y, cardWidth, height, "SCANNED", report.TotalImages.ToString(CultureInfo.InvariantCulture), ColorTextPrimary, XColors.White);
        DrawKpiCard(
            gfx,
            x + cardWidth + gap,
            y,
            cardWidth,
            height,
            "INSPECT REQUIRED",
            report.InspectRequiredCount.ToString(CultureInfo.InvariantCulture),
            report.InspectRequiredCount > 0 ? ColorAlert : ColorTextPrimary,
            report.InspectRequiredCount > 0 ? ColorAlertTint : XColors.White);
        DrawKpiCard(
            gfx,
            x + ((cardWidth + gap) * 2),
            y,
            cardWidth,
            height,
            "PASS",
            report.PassCount.ToString(CultureInfo.InvariantCulture),
            ColorPass,
            ColorPassTint);
        DrawKpiCard(
            gfx,
            x + ((cardWidth + gap) * 3),
            y,
            cardWidth,
            height,
            "TOTAL DEFECTS",
            report.TotalDefects.ToString(CultureInfo.InvariantCulture),
            ColorTextPrimary,
            XColors.White);

        return y + height;
    }

    private static void DrawKpiCard(
        XGraphics gfx,
        double x,
        double y,
        double width,
        double height,
        string label,
        string value,
        XColor valueColor,
        XColor backgroundColor)
    {
        gfx.DrawRectangle(new XPen(ColorBorder, 0.75), new XSolidBrush(backgroundColor), new PdfXRect(x, y, width, height));

        var labelFont = new XFont("Segoe UI", 7.5, XFontStyleEx.Bold);
        double valueFontSize = value.Length > 10 ? 10.0 : 12.5;
        var valueFont = new XFont("Segoe UI", valueFontSize, XFontStyleEx.Bold);
        while (valueFontSize > 7.5 && gfx.MeasureString(value, valueFont).Width > width - 20)
        {
            valueFontSize -= 0.5;
            valueFont = new XFont("Segoe UI", valueFontSize, XFontStyleEx.Bold);
        }

        gfx.DrawString(
            label,
            labelFont,
            new XSolidBrush(ColorTextMuted),
            new PdfXRect(x + 10, y + 6, width - 20, 14),
            XStringFormats.TopLeft);

        gfx.DrawString(
            value,
            valueFont,
            new XSolidBrush(valueColor),
            new PdfXRect(x + 10, y + 20, width - 20, 22),
            XStringFormats.TopLeft);
    }

    private static double DrawFramedImage(
        XGraphics gfx,
        XImage image,
        double x,
        double y,
        double maxWidth,
        double maxHeight)
    {
        double imgW = image.PointWidth;
        double imgH = image.PointHeight;
        double scale = Math.Min(maxWidth / imgW, maxHeight / imgH);
        double drawW = imgW * scale;
        double drawH = imgH * scale;
        double drawX = x + ((maxWidth - drawW) / 2.0);
        double drawY = y + 4.0;

        double frameHeight = drawH + 8.0;
        gfx.DrawRectangle(new XPen(ColorBorder, 0.75), XBrushes.White, new PdfXRect(x, y, maxWidth, frameHeight));
        gfx.DrawImage(image, drawX, drawY, drawW, drawH);

        return y + frameHeight;
    }

    private static double DrawSectionTitle(XGraphics gfx, double x, double y, string title)
    {
        var font = new XFont("Segoe UI", 10.5, XFontStyleEx.Bold);
        gfx.DrawString(title, font, new XSolidBrush(ColorTextPrimary), new PdfXRect(x, y, 400, 16), XStringFormats.TopLeft);
        return y + 18;
    }

    private static void DrawEmptyNoticeBox(XGraphics gfx, double x, double y, double width, string message)
    {
        var font = new XFont("Segoe UI", 9.0, XFontStyleEx.Regular);
        gfx.DrawRectangle(new XPen(ColorBorder, 0.75), new XSolidBrush(ColorSurfaceMuted), new PdfXRect(x, y, width, 30));
        gfx.DrawString(message, font, new XSolidBrush(ColorTextSecondary), new PdfXRect(x + 10, y, width - 20, 30), XStringFormats.CenterLeft);
    }

    private static void DrawPaginatedDefectTable(
        PdfDocument document,
        ref PdfPage page,
        ref XGraphics gfx,
        double x,
        double y,
        double width,
        double maxY,
        string headerTitle,
        string contextLabel,
        IReadOnlyList<DetectionResult> detections)
    {
        double[] colWidths = [34, 110, 82, 138, width - 364];
        string[] headers = ["#", "Class", "Confidence", "Location (px)", "Size (px / px²)"];
        const double headerRowHeight = 22.0;
        const double dataRowHeight = 19.0;

        y = DrawSectionTitle(gfx, x, y, "Detected Surface Defects");
        y += 4;

        if (y + headerRowHeight + dataRowHeight > maxY)
        {
            gfx.Dispose();
            page = CreateA4Page(document);
            gfx = XGraphics.FromPdfPage(page);
            y = DrawContinuationHeader(gfx, page.Width.Point, headerTitle, contextLabel);
            y = DrawSectionTitle(gfx, x, y, "Detected Surface Defects (cont.)");
            y += 4;
        }

        y = DrawTableHeaderRow(gfx, x, y, width, headerRowHeight, colWidths, headers);

        var cellFont = new XFont("Consolas", 8.2, XFontStyleEx.Regular);
        var classFont = new XFont("Segoe UI", 8.5, XFontStyleEx.Bold);

        for (int i = 0; i < detections.Count; i++)
        {
            if (y + dataRowHeight > maxY)
            {
                gfx.Dispose();
                page = CreateA4Page(document);
                gfx = XGraphics.FromPdfPage(page);
                y = DrawContinuationHeader(gfx, page.Width.Point, headerTitle, contextLabel);
                y = DrawSectionTitle(gfx, x, y, "Detected Surface Defects (cont.)");
                y += 4;
                y = DrawTableHeaderRow(gfx, x, y, width, headerRowHeight, colWidths, headers);
            }

            DetectionResult d = detections[i];
            XBrush rowBg = (i % 2 == 1) ? new XSolidBrush(ColorSurfaceMuted) : XBrushes.White;
            gfx.DrawRectangle(rowBg, new PdfXRect(x, y, width, dataRowHeight));
            gfx.DrawLine(new XPen(ColorBorder, 0.5), x, y + dataRowHeight, x + width, y + dataRowHeight);

            string[] cells =
            [
                (i + 1).ToString(CultureInfo.InvariantCulture),
                d.ClassName,
                $"{d.Confidence * 100f:F1}%",
                $"({d.X1:F0}, {d.Y1:F0}) - ({d.X2:F0}, {d.Y2:F0})",
                $"{d.Width:F0}×{d.Height:F0} / {d.Area:F0} px²"
            ];

            double cx = x;
            for (int c = 0; c < cells.Length; c++)
            {
                XFont font = c == 1 ? classFont : cellFont;
                XStringFormat fmt = c == 0 ? XStringFormats.Center : XStringFormats.CenterLeft;
                double padLeft = c == 0 ? 0 : 8;
                gfx.DrawString(
                    cells[c],
                    font,
                    new XSolidBrush(ColorTextPrimary),
                    new PdfXRect(cx + padLeft, y, colWidths[c] - padLeft, dataRowHeight),
                    fmt);
                cx += colWidths[c];
            }

            y += dataRowHeight;
        }
    }

    private static double DrawClassBreakdownTable(
        XGraphics gfx,
        double x,
        double y,
        double width,
        IReadOnlyDictionary<string, int> countsByClass,
        int totalDefects)
    {
        string[] knownClasses = ["crack", "dent", "missing-head", "paint-off", "scratch"];
        var orderedRows = new List<(string ClassName, int Count)>();

        foreach (string cls in knownClasses)
        {
            countsByClass.TryGetValue(cls, out int count);
            orderedRows.Add((cls, count));
        }

        foreach (KeyValuePair<string, int> kvp in countsByClass)
        {
            if (!knownClasses.Contains(kvp.Key, StringComparer.OrdinalIgnoreCase))
            {
                orderedRows.Add((kvp.Key, kvp.Value));
            }
        }

        double[] colWidths = [220, 120, width - 340];
        string[] headers = ["Defect Class", "Count", "Share"];
        const double headerRowHeight = 20.0;
        const double dataRowHeight = 18.0;

        y = DrawTableHeaderRow(gfx, x, y, width, headerRowHeight, colWidths, headers);
        var nameFont = new XFont("Segoe UI", 8.5, XFontStyleEx.Bold);
        var numFont = new XFont("Consolas", 8.5, XFontStyleEx.Regular);

        for (int i = 0; i < orderedRows.Count; i++)
        {
            (string className, int count) = orderedRows[i];
            double share = totalDefects > 0 ? (count * 100.0 / totalDefects) : 0.0;

            XBrush rowBg = (i % 2 == 1) ? new XSolidBrush(ColorSurfaceMuted) : XBrushes.White;
            gfx.DrawRectangle(rowBg, new PdfXRect(x, y, width, dataRowHeight));
            gfx.DrawLine(new XPen(ColorBorder, 0.5), x, y + dataRowHeight, x + width, y + dataRowHeight);

            gfx.DrawString(className, nameFont, new XSolidBrush(ColorTextPrimary), new PdfXRect(x + 8, y, colWidths[0] - 8, dataRowHeight), XStringFormats.CenterLeft);
            gfx.DrawString(count.ToString(CultureInfo.InvariantCulture), numFont, new XSolidBrush(ColorTextPrimary), new PdfXRect(x + colWidths[0] + 8, y, colWidths[1] - 8, dataRowHeight), XStringFormats.CenterLeft);
            gfx.DrawString($"{share:F1}%", numFont, new XSolidBrush(ColorTextSecondary), new PdfXRect(x + colWidths[0] + colWidths[1] + 8, y, colWidths[2] - 8, dataRowHeight), XStringFormats.CenterLeft);

            y += dataRowHeight;
        }

        return y;
    }

    private static void DrawPaginatedBatchFileTable(
        PdfDocument document,
        ref PdfPage page,
        ref XGraphics gfx,
        double x,
        double y,
        double width,
        double maxY,
        string headerTitle,
        IReadOnlyList<BatchImageResult> items)
    {
        double[] colWidths = [28, 185, 86, 84, 52, width - 435];
        string[] headers = ["#", "File", "Resolution", "Mode", "Defects", "Status"];
        const double headerRowHeight = 20.0;
        const double dataRowHeight = 18.0;

        if (items.Count == 0)
        {
            DrawEmptyNoticeBox(gfx, x, y, width, "No supported images were processed in the selected folder.");
            return;
        }

        if (y + headerRowHeight + dataRowHeight > maxY)
        {
            gfx.Dispose();
            page = CreateA4Page(document);
            gfx = XGraphics.FromPdfPage(page);
            y = DrawContinuationHeader(gfx, page.Width.Point, headerTitle, "File Index");
            y = DrawSectionTitle(gfx, x, y, "Inspected File Index (cont.)");
            y += 4;
        }

        y = DrawTableHeaderRow(gfx, x, y, width, headerRowHeight, colWidths, headers);
        var cellFont = new XFont("Consolas", 8.0, XFontStyleEx.Regular);
        var statusFont = new XFont("Segoe UI", 8.0, XFontStyleEx.Bold);

        for (int i = 0; i < items.Count; i++)
        {
            if (y + dataRowHeight > maxY)
            {
                gfx.Dispose();
                page = CreateA4Page(document);
                gfx = XGraphics.FromPdfPage(page);
                y = DrawContinuationHeader(gfx, page.Width.Point, headerTitle, "File Index");
                y = DrawSectionTitle(gfx, x, y, "Inspected File Index (cont.)");
                y += 4;
                y = DrawTableHeaderRow(gfx, x, y, width, headerRowHeight, colWidths, headers);
            }

            BatchImageResult item = items[i];
            XBrush rowBg = (i % 2 == 1) ? new XSolidBrush(ColorSurfaceMuted) : XBrushes.White;
            gfx.DrawRectangle(rowBg, new PdfXRect(x, y, width, dataRowHeight));
            gfx.DrawLine(new XPen(ColorBorder, 0.5), x, y + dataRowHeight, x + width, y + dataRowHeight);

            string resText = item.IsError ? "—" : $"{item.ImageWidth}×{item.ImageHeight}";
            string modeText = item.IsError ? "—" : (item.UsedTiling ? $"SAHI ({item.TileCount})" : "Standard");
            string fileText = TruncateToWidth(gfx, item.FileName, cellFont, colWidths[1] - 12);

            double cx = x;
            gfx.DrawString((i + 1).ToString(CultureInfo.InvariantCulture), cellFont, new XSolidBrush(ColorTextPrimary), new PdfXRect(cx, y, colWidths[0], dataRowHeight), XStringFormats.Center);
            cx += colWidths[0];

            gfx.DrawString(fileText, cellFont, new XSolidBrush(ColorTextPrimary), new PdfXRect(cx + 6, y, colWidths[1] - 8, dataRowHeight), XStringFormats.CenterLeft);
            cx += colWidths[1];

            gfx.DrawString(resText, cellFont, new XSolidBrush(ColorTextSecondary), new PdfXRect(cx + 6, y, colWidths[2] - 8, dataRowHeight), XStringFormats.CenterLeft);
            cx += colWidths[2];

            gfx.DrawString(modeText, cellFont, new XSolidBrush(ColorTextSecondary), new PdfXRect(cx + 6, y, colWidths[3] - 8, dataRowHeight), XStringFormats.CenterLeft);
            cx += colWidths[3];

            gfx.DrawString(item.TotalDefects.ToString(CultureInfo.InvariantCulture), cellFont, new XSolidBrush(ColorTextPrimary), new PdfXRect(cx + 6, y, colWidths[4] - 8, dataRowHeight), XStringFormats.CenterLeft);
            cx += colWidths[4];

            XColor statusColor = item.IsError || item.HasDefects ? ColorAlert : ColorPass;
            gfx.DrawString(item.Status, statusFont, new XSolidBrush(statusColor), new PdfXRect(cx + 6, y, colWidths[5] - 8, dataRowHeight), XStringFormats.CenterLeft);

            y += dataRowHeight;
        }
    }

    private static double DrawTableHeaderRow(
        XGraphics gfx,
        double x,
        double y,
        double width,
        double rowHeight,
        double[] colWidths,
        string[] headers)
    {
        gfx.DrawRectangle(new XSolidBrush(ColorHeaderBg), new PdfXRect(x, y, width, rowHeight));
        var headerFont = new XFont("Segoe UI", 8.2, XFontStyleEx.Bold);

        double cx = x;
        for (int i = 0; i < headers.Length; i++)
        {
            XStringFormat fmt = i == 0 && headers[i] == "#" ? XStringFormats.Center : XStringFormats.CenterLeft;
            double padLeft = i == 0 && headers[i] == "#" ? 0 : 8;
            gfx.DrawString(
                headers[i],
                headerFont,
                XBrushes.White,
                new PdfXRect(cx + padLeft, y, colWidths[i] - padLeft, rowHeight),
                fmt);
            cx += colWidths[i];
        }

        return y + rowHeight;
    }

    private static void DrawPageFooters(PdfDocument document)
    {
        int totalPages = document.PageCount;
        var disclaimerFont = new XFont("Segoe UI", 7.2, XFontStyleEx.Regular);
        var pageFont = new XFont("Consolas", 7.8, XFontStyleEx.Regular);

        for (int i = 0; i < totalPages; i++)
        {
            PdfPage page = document.Pages[i];
            using XGraphics gfx = XGraphics.FromPdfPage(page);
            double footerY = page.Height.Point - PageMargin - 16.0;
            double contentWidth = page.Width.Point - (2 * PageMargin);

            gfx.DrawLine(new XPen(ColorBorder, 0.75), PageMargin, footerY - 4, page.Width.Point - PageMargin, footerY - 4);

            gfx.DrawString(
                AcademicDisclaimer,
                disclaimerFont,
                new XSolidBrush(ColorTextMuted),
                new PdfXRect(PageMargin, footerY, contentWidth - 80, 14),
                XStringFormats.CenterLeft);

            gfx.DrawString(
                $"Page {i + 1} of {totalPages}",
                pageFont,
                new XSolidBrush(ColorTextSecondary),
                new PdfXRect(page.Width.Point - PageMargin - 80, footerY, 80, 14),
                XStringFormats.CenterRight);
        }
    }

    private static string TruncateToWidth(XGraphics gfx, string text, XFont font, double maxWidth)
    {
        if (string.IsNullOrEmpty(text) || gfx.MeasureString(text, font).Width <= maxWidth)
        {
            return text;
        }

        const string ellipsis = "...";
        int len = text.Length;
        while (len > 1)
        {
            len--;
            string candidate = text[..len] + ellipsis;
            if (gfx.MeasureString(candidate, font).Width <= maxWidth)
            {
                return candidate;
            }
        }

        return ellipsis;
    }

    private static void EnsureOutputDirectory(string outputPdfPath)
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(outputPdfPath));
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static void DisposeTrackedResources(List<XImage> images, List<MemoryStream> streams)
    {
        foreach (XImage image in images)
        {
            image.Dispose();
        }

        foreach (MemoryStream stream in streams)
        {
            stream.Dispose();
        }
    }

    private static void EnsureFontResolverRegistered()
    {
        lock (FontResolverLock)
        {
            if (GlobalFontSettings.FontResolver is null)
            {
                GlobalFontSettings.FontResolver = new WindowsSystemFontResolver();
            }
        }
    }
}
