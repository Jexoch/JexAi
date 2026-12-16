using JexAi.Core.Models;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace JexAi.App.Reporting;

/// <summary>
/// Renders defect bounding boxes, 2D non-overlapping edge-clamped labels, and connector lines onto an image.
/// </summary>
public sealed class AnnotatedImageRenderer
{
    public Image<Rgb24> Annotate(Image<Rgb24> source, IReadOnlyList<DetectionResult> detections)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(detections);

        Image<Rgb24> annotated = source.Clone();
        if (detections.Count == 0 || annotated.Width <= 0 || annotated.Height <= 0)
        {
            return annotated;
        }

        float imageWidth = annotated.Width;
        float imageHeight = annotated.Height;

        float factor = Math.Max(0.78f, Math.Min(imageWidth, imageHeight) / 640f);
        float thickness = Math.Max(1.8f, 2.2f * factor);
        float fontSize = 13f * factor;
        float padH = 4f * factor;
        float padV = 2.5f * factor;
        float gap = 3f * factor;
        float connectorThreshold = 10f * factor;
        float connectorThickness = Math.Max(1.0f, 1.3f * factor);

        FontFamily family = SystemFonts.TryGet("Segoe UI", out FontFamily resolvedFamily)
            ? resolvedFamily
            : SystemFonts.Families.First();
        Font font = family.CreateFont(fontSize, FontStyle.Bold);
        var textOptions = new TextOptions(font);

        var items = new List<(int Index, DetectionResult Detection, RectangleF BoxRect, Color Color)>(detections.Count);
        for (int i = 0; i < detections.Count; i++)
        {
            DetectionResult d = detections[i];
            float x1 = Math.Clamp(d.X1, 0f, imageWidth);
            float y1 = Math.Clamp(d.Y1, 0f, imageHeight);
            float x2 = Math.Clamp(d.X2, 0f, imageWidth);
            float y2 = Math.Clamp(d.Y2, 0f, imageHeight);
            float w = x2 - x1;
            float h = y2 - y1;
            if (!(w > 0f && h > 0f))
            {
                continue;
            }

            items.Add((i, d, new RectangleF(x1, y1, w, h), GetColorForClass(d.ClassId)));
        }

        if (items.Count == 0)
        {
            return annotated;
        }

        annotated.Mutate(ctx =>
        {
            // Pass 1: Draw all bounding box outlines first so badges render cleanly on top.
            foreach (var item in items)
            {
                ctx.Draw(
                    item.Color,
                    thickness,
                    new RectangularPolygon(item.BoxRect.X, item.BoxRect.Y, item.BoxRect.Width, item.BoxRect.Height));
            }

            // Pass 2: Compute all non-overlapping badge rects first, then draw connectors below all badges.
            var orderedItems = items
                .OrderByDescending(item => item.Detection.Confidence)
                .ThenBy(item => item.Index)
                .ToList();

            var placedLabelRects = new List<RectangleF>(orderedItems.Count);
            var labelLayouts = new List<(Color Color, string Label, FontRectangle Size, RectangleF PlacedRect, bool HasConnector, PointF BadgeAnchor, PointF TargetCorner)>(orderedItems.Count);

            foreach (var item in orderedItems)
            {
                DetectionResult d = item.Detection;
                string label = $"#{item.Index + 1} {d.ClassName} {d.Confidence * 100f:F1}%";

                FontRectangle advance = TextMeasurer.MeasureAdvance(label, textOptions);
                FontRectangle size = TextMeasurer.MeasureSize(label, textOptions);

                float badgeWidth = MathF.Ceiling(Math.Max(size.Width, advance.Width)) + padH * 2f + 3f * factor;
                float badgeHeight = MathF.Ceiling(Math.Max(size.Height, fontSize)) + padV * 2f;

                RectangleF placedRect = FindNonOverlappingLabelRect(
                    item.BoxRect,
                    badgeWidth,
                    badgeHeight,
                    imageWidth,
                    imageHeight,
                    thickness,
                    gap,
                    placedLabelRects);

                placedLabelRects.Add(placedRect);

                bool hasConnector = ComputeRectEdgeDistance(placedRect, item.BoxRect) > connectorThreshold;
                PointF targetCorner = default;
                PointF badgeAnchor = default;
                if (hasConnector)
                {
                    targetCorner = FindNearestBoxCorner(placedRect, item.BoxRect);
                    badgeAnchor = ClampPointToRect(targetCorner, placedRect);
                }

                labelLayouts.Add((item.Color, label, size, placedRect, hasConnector, badgeAnchor, targetCorner));
            }

            // Pass 2a: Draw all connector lines before any badge fill/text so pills stay cleanly on top.
            foreach (var layout in labelLayouts)
            {
                if (layout.HasConnector)
                {
                    ctx.DrawLine(layout.Color, connectorThickness, layout.BadgeAnchor, layout.TargetCorner);
                }
            }

            // Pass 2b: Draw all badge fills and white labels above boxes and connectors.
            foreach (var layout in labelLayouts)
            {
                ctx.Fill(
                    layout.Color,
                    new RectangularPolygon(layout.PlacedRect.X, layout.PlacedRect.Y, layout.PlacedRect.Width, layout.PlacedRect.Height));

                float textX = layout.PlacedRect.X + padH - Math.Min(0f, layout.Size.X);
                float textY = layout.PlacedRect.Y + (layout.PlacedRect.Height - layout.Size.Height) * 0.5f - layout.Size.Y;
                ctx.DrawText(layout.Label, font, Color.White, new PointF(textX, textY));
            }
        });

        return annotated;
    }

    private static Color GetColorForClass(int classId) => classId switch
    {
        0 => Color.FromRgb(0xDC, 0x26, 0x26), // crack
        1 => Color.FromRgb(0x25, 0x63, 0xEB), // dent
        2 => Color.FromRgb(0x15, 0x80, 0x3D), // missing-head
        3 => Color.FromRgb(0xD9, 0x77, 0x06), // paint-off
        4 => Color.FromRgb(0x7E, 0x22, 0xCE), // scratch
        _ => Color.FromRgb(0x3F, 0x3F, 0x46)  // default
    };

    private static RectangleF FindNonOverlappingLabelRect(
        RectangleF boxRect,
        float badgeWidth,
        float badgeHeight,
        float imageWidth,
        float imageHeight,
        float baseThickness,
        float gap,
        IReadOnlyList<RectangleF> placedRects)
    {
        float stepY = badgeHeight + gap;
        float stepX = badgeWidth + gap;
        float collisionMargin = gap * 0.5f;

        var candidates = new List<RectangleF>(101)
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

        // (f) Vertical, side, and horizontal nudges stepped by badge height/width + gap
        const int maxNudgeSteps = 8;
        for (int step = 1; step <= maxNudgeSteps; step++)
        {
            float dy = step * stepY;
            float dx = step * stepX;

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

        RectangleF bestRect = candidates[0];
        float bestOverlap = float.PositiveInfinity;
        float bestDistance = float.PositiveInfinity;

        foreach (RectangleF candidate in candidates)
        {
            float overlapWithMargin = ComputeTotalOverlapArea(candidate, placedRects, collisionMargin);
            if (overlapWithMargin <= 0f)
            {
                return candidate;
            }

            float rawOverlap = ComputeTotalOverlapArea(candidate, placedRects, 0f);
            float edgeDist = ComputeRectEdgeDistance(candidate, boxRect);

            if (rawOverlap < bestOverlap - 1e-3f ||
                (MathF.Abs(rawOverlap - bestOverlap) <= 1e-3f && edgeDist < bestDistance))
            {
                bestOverlap = rawOverlap;
                bestDistance = edgeDist;
                bestRect = candidate;
            }
        }

        return bestRect;
    }

    private static RectangleF ClampRectToImage(
        float x,
        float y,
        float width,
        float height,
        float imageWidth,
        float imageHeight)
    {
        float clampedWidth = Math.Min(width, imageWidth);
        float clampedHeight = Math.Min(height, imageHeight);
        float clampedX = Math.Clamp(x, 0f, Math.Max(0f, imageWidth - clampedWidth));
        float clampedY = Math.Clamp(y, 0f, Math.Max(0f, imageHeight - clampedHeight));
        return new RectangleF(clampedX, clampedY, clampedWidth, clampedHeight);
    }

    private static float ComputeTotalOverlapArea(
        RectangleF candidate,
        IReadOnlyList<RectangleF> placedRects,
        float margin)
    {
        float totalArea = 0f;
        float cLeft = candidate.Left - margin;
        float cTop = candidate.Top - margin;
        float cRight = candidate.Right + margin;
        float cBottom = candidate.Bottom + margin;

        for (int i = 0; i < placedRects.Count; i++)
        {
            RectangleF other = placedRects[i];
            float ix1 = Math.Max(cLeft, other.Left - margin);
            float iy1 = Math.Max(cTop, other.Top - margin);
            float ix2 = Math.Min(cRight, other.Right + margin);
            float iy2 = Math.Min(cBottom, other.Bottom + margin);

            if (ix2 > ix1 && iy2 > iy1)
            {
                totalArea += (ix2 - ix1) * (iy2 - iy1);
            }
        }

        return totalArea;
    }

    private static float ComputeRectEdgeDistance(RectangleF a, RectangleF b)
    {
        float dx = Math.Max(0f, Math.Max(b.Left - a.Right, a.Left - b.Right));
        float dy = Math.Max(0f, Math.Max(b.Top - a.Bottom, a.Top - b.Bottom));
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static PointF FindNearestBoxCorner(RectangleF badgeRect, RectangleF boxRect)
    {
        float badgeCenterX = badgeRect.Left + badgeRect.Width * 0.5f;
        float badgeCenterY = badgeRect.Top + badgeRect.Height * 0.5f;

        PointF[] corners =
        [
            new PointF(boxRect.Left, boxRect.Top),
            new PointF(boxRect.Right, boxRect.Top),
            new PointF(boxRect.Left, boxRect.Bottom),
            new PointF(boxRect.Right, boxRect.Bottom)
        ];

        PointF nearest = corners[0];
        float minDistSq = float.PositiveInfinity;

        foreach (PointF corner in corners)
        {
            float dx = corner.X - badgeCenterX;
            float dy = corner.Y - badgeCenterY;
            float distSq = dx * dx + dy * dy;
            if (distSq < minDistSq)
            {
                minDistSq = distSq;
                nearest = corner;
            }
        }

        return nearest;
    }

    private static PointF ClampPointToRect(PointF point, RectangleF rect)
    {
        return new PointF(
            Math.Clamp(point.X, rect.Left, rect.Right),
            Math.Clamp(point.Y, rect.Top, rect.Bottom));
    }
}
