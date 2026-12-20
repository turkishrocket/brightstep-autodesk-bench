using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DeedPlotter.Core;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace DeedPlotter.Ocr
{
    /// <summary>
    /// Reads typed or printed text from a PDF or an image on this PC: Windows.Data.Pdf renders each page, Windows.Media.Ocr
    /// (English) reads it. Nothing leaves the computer. GA WinRT APIs (Windows 10 1809+).
    /// </summary>
    public sealed class WindowsOcrReader : IOcrReader
    {
        public const int MaxPages = 20;

        public string ReadFile(string path) => Task.Run(() => ReadAsync(path)).GetAwaiter().GetResult();

        static OcrEngine Engine()
        {
            var e = OcrEngine.TryCreateFromLanguage(new Language("en-US")) ?? OcrEngine.TryCreateFromUserProfileLanguages();
            if (e == null) throw new InvalidOperationException("Windows has no English text recognition installed. Add English under Settings > Time & language > Language, or paste the text instead.");
            return e;
        }

        static async Task<string> ReadAsync(string path)
        {
            var engine = Engine();
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            var sb = new StringBuilder();
            if (string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase))
            {
                var pdf = await PdfDocument.LoadFromFileAsync(file);
                uint n = Math.Min(pdf.PageCount, (uint)MaxPages);
                for (uint i = 0; i < n; i++)
                {
                    using (var page = pdf.GetPage(i))
                    using (var stream = new InMemoryRandomAccessStream())
                    {
                        // about 300 dpi for a letter page, kept under the engine's size limit
                        uint w = (uint)Math.Min(OcrEngine.MaxImageDimension, Math.Max(1000, page.Size.Width * 300 / 72));
                        await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = w });
                        sb.Append(await ReadStream(engine, stream)).Append("\n\n");
                    }
                }
                if (pdf.PageCount > MaxPages) sb.Append("[Only the first " + MaxPages + " pages were read.]");
            }
            else
            {
                using (var stream = await file.OpenAsync(FileAccessMode.Read)) sb.Append(await ReadStream(engine, stream));
            }
            return sb.ToString().Trim();
        }

        static async Task<string> ReadStream(OcrEngine engine, IRandomAccessStream stream)
        {
            var decoder = await BitmapDecoder.CreateAsync(stream);
            uint max = OcrEngine.MaxImageDimension;
            var transform = new BitmapTransform();
            if (decoder.PixelWidth > max || decoder.PixelHeight > max)
            {
                double k = Math.Min((double)max / decoder.PixelWidth, (double)max / decoder.PixelHeight);
                transform.ScaledWidth = (uint)(decoder.PixelWidth * k); transform.ScaledHeight = (uint)(decoder.PixelHeight * k);
            }
            using (var bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                       ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage))
            {
                var result = await engine.RecognizeAsync(bmp);
                return string.Join("\n", result.Lines.Select(l => l.Text));
            }
        }
    }
}
