using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BitmapSource = System.Windows.Media.Imaging.BitmapSource;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;
using PngBitmapEncoder = System.Windows.Media.Imaging.PngBitmapEncoder;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Dayline
{
    // Reads the text in a photo or screenshot with the OCR built into Windows. Nothing leaves the PC.
    public static class PhotoText
    {
        public static readonly string[] Kinds = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".heic", ".webp" };

        public static bool IsPhoto(string path)
        {
            return path != null && Kinds.Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        public static bool Available
        {
            get { try { return OcrEngine.TryCreateFromUserProfileLanguages() != null; } catch (Exception) { return false; } }
        }

        static Task<T> Wait<T>(IAsyncOperation<T> op)
        {
            var done = new TaskCompletionSource<T>();
            op.Completed = (o, s) =>
            {
                if (s == AsyncStatus.Completed) done.TrySetResult(o.GetResults());
                else if (s == AsyncStatus.Error) done.TrySetException(o.ErrorCode);
                else done.TrySetCanceled();
            };
            return done.Task;
        }

        // One string per line of text, top to bottom.
        public static async Task<List<string>> ReadFile(string path)
        {
            OcrEngine engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) throw new InvalidOperationException("Windows has no text-reading language installed. Add one in Settings, Time & language, Language.");
            StorageFile file = await Wait(StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)));
            IRandomAccessStream stream = await Wait(file.OpenAsync(FileAccessMode.Read));
            try
            {
                BitmapDecoder decoder = await Wait(BitmapDecoder.CreateAsync(stream));
                uint max = OcrEngine.MaxImageDimension;
                uint w = decoder.PixelWidth, h = decoder.PixelHeight;
                SoftwareBitmap bitmap;
                if (w > max || h > max)
                {
                    double scale = Math.Min((double)max / w, (double)max / h);
                    var shrink = new BitmapTransform { ScaledWidth = (uint)(w * scale), ScaledHeight = (uint)(h * scale), InterpolationMode = BitmapInterpolationMode.Fant };
                    bitmap = await Wait(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, shrink, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage));
                }
                else bitmap = await Wait(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage));
                OcrResult result = await Wait(engine.RecognizeAsync(bitmap));
                return result.Lines.Select(l => l.Text).ToList();
            }
            finally { stream.Dispose(); }
        }

        // A pasted screenshot: saved to a temporary file just long enough to read it.
        public static async Task<List<string>> ReadImage(BitmapSource image)
        {
            string temp = Path.Combine(Path.GetTempPath(), "dayline-photo-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using (var f = File.Create(temp)) encoder.Save(f);
                return await ReadFile(temp);
            }
            finally { try { File.Delete(temp); } catch (IOException) { } }
        }

        // OCR lines become tasks: list markers dropped, stray marks and lone numbers skipped.
        public static List<string> Items(IEnumerable<string> lines)
        {
            return Aisles.Lines(string.Join("\n", lines))
                .Select(l => l.Trim(' ', '.', ',', ';', ':', '|', '_', '~'))
                .Where(l => l.Count(char.IsLetter) >= 2)
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .Take(50)
                .ToList();
        }
    }
}
