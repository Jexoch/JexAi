using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using JexAi.Core.Models;


namespace JexAi.Core.Rendering;

public class DefectAnnotator
{
    public Image<Rgb24> Annotate(Image<Rgb24> source, IReadOnlyList<DetectionResult> detections)
    {
        Image<Rgb24> annotated = PhotoClonner(source);
        float factor = Math.Max(1f, Math.Min(annotated.Width, annotated.Height) / 640f);
        float thickness = 2.5f * factor;
        float fontSize = 14f * factor;
        var family = SystemFonts.TryGet("Segoe UI", out var f) ? f : SystemFonts.Families.First();
        var font = family.CreateFont(fontSize, FontStyle.Bold);
        annotated.Mutate(ctx =>
        {
            foreach (var d in detections)
            {
                var color = GetColorForClass(d.ClassId);
                ctx.Draw(color, thickness, new RectangularPolygon(d.X1, d.Y1, d.Width, d.Height));
                string label = $"{d.ClassName} {d.Confidence * 100f:F1}%";
                var textSize = TextMeasurer.MeasureSize(label, new TextOptions(font));
                float labelY = Math.Max(0f, d.Y1 - textSize.Height - 4f);
                ctx.Fill(color, new RectangularPolygon(d.X1, labelY, textSize.Width + 6f, textSize.Height + 4f));
                ctx.DrawText(label, font, Color.White, new PointF(d.X1 + 3f, labelY + 2f));
            }
        });
        return annotated;
    }

    private static Color GetColorForClass(int classId)
    {
        switch (classId)
        {
            case 0: // Crack
                return Color.Red;
            case 1: // Dent
                return Color.Blue;
            case 2: // missing-head
                return Color.Green;
            case 3: // paint-off
                return Color.Orange;
            case 4: // scratch
                return Color.Purple;
            default:
                return Color.White;
        }
    }

    public Image<Rgb24> PhotoClonner(Image<Rgb24> source)
    {
        return source.Clone();
    }
}
