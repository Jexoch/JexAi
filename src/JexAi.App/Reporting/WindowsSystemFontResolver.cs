using System.Collections.Concurrent;
using System.IO;
using PdfSharp.Fonts;

namespace JexAi.App.Reporting;


internal sealed class WindowsSystemFontResolver : IFontResolver
{
    private const string SegoeRegularKey = "SegoeUI#Regular";
    private const string SegoeBoldKey = "SegoeUI#Bold";
    private const string ConsolasRegularKey = "Consolas#Regular";
    private const string ConsolasBoldKey = "Consolas#Bold";

    private readonly string _fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
    private readonly ConcurrentDictionary<string, byte[]> _fontCache = new(StringComparer.Ordinal);

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
    {
        string normalized = (familyName ?? string.Empty).Trim();

        if (normalized.Equals("Consolas", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Courier New", StringComparison.OrdinalIgnoreCase))
        {
            return new FontResolverInfo(isBold ? ConsolasBoldKey : ConsolasRegularKey);
        }

        return new FontResolverInfo(isBold ? SegoeBoldKey : SegoeRegularKey);
    }

    public byte[]? GetFont(string faceName)
    {
        return _fontCache.GetOrAdd(faceName, LoadFontBytes);
    }

    private byte[] LoadFontBytes(string faceName)
    {
        (string primary, string fallback) = faceName switch
        {
            SegoeBoldKey => ("segoeuib.ttf", "arialbd.ttf"),
            SegoeRegularKey => ("segoeui.ttf", "arial.ttf"),
            ConsolasBoldKey => ("consolab.ttf", "courbd.ttf"),
            ConsolasRegularKey => ("consola.ttf", "cour.ttf"),
            _ => ("segoeui.ttf", "arial.ttf")
        };

        string primaryPath = Path.Combine(_fontsDir, primary);
        if (File.Exists(primaryPath))
        {
            return File.ReadAllBytes(primaryPath);
        }

        string fallbackPath = Path.Combine(_fontsDir, fallback);
        if (File.Exists(fallbackPath))
        {
            return File.ReadAllBytes(fallbackPath);
        }

        throw new FileNotFoundException($"Required system font '{primary}' (or fallback '{fallback}') not found in '{_fontsDir}'.");
    }
}
