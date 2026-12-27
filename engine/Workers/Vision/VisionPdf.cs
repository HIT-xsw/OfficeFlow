using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UglyToad.PdfPig;

namespace OfficeFlow;

public static partial class Vision
{
    private static void ReadTextLayers(string path, Dictionary<int, Page> layers, List<int> scan)
    {
        // If PdfPig cannot decode a page, retain good pages and ask the system renderer for the rest.
        try
        {
            using var document = PdfDocument.Open(path);
            if (document.NumberOfPages > 500) throw new InvalidDataException("单次最多处理 500 页，请先拆分。");
            for (int n = 1; n <= document.NumberOfPages; n++)
            {
                try
                {
                    var page = document.GetPage(n);
                    var words = page.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).Select(w =>
                    {
                        var r = w.BoundingBox;
                        return new Token(w.Text, r.BottomLeft.X, page.Height - r.TopLeft.Y, r.Width, r.Height, 0);
                    }).Where(w => w.W > 0 && w.H > 0).Take(50001).ToArray();

                    if (words.Length == 0 || words.Any(w => w.Text.Contains('\uFFFD') || w.Text.Any(char.IsControl)))
                    {
                        scan.Add(n);
                        continue;
                    }
                    if (page.NumberOfImages > 0 && page.GetImages().Any(image =>
                        image.BoundingBox.Width * image.BoundingBox.Height > page.Width * page.Height * 0.12))
                        scan.Add(n);
                    layers[n] = new Page(n, page.Width, page.Height, "文字层", words, []);
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or UnauthorizedAccessException))
                {
                    scan.Add(n);
                }
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or UnauthorizedAccessException or InvalidDataException))
        {
            layers.Clear();
            scan.Clear();
        }
    }
}
