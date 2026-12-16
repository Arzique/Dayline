using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace Dayline
{
    // Reads the text in a photo or screenshot with the text reader built into the system:
    // Windows' OCR engine, or the Vision framework on a Mac. Nothing leaves the computer.
    public static class PhotoText
    {
        public static readonly string[] Kinds = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".heic", ".webp" };

        public static bool IsPhoto(string path)
        {
            return path != null && Kinds.Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        public static bool Available { get { return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(); } }

        const string WindowsScript = @"
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType = WindowsRuntime]
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($op, [Type]$t) { $task = $asTask.MakeGenericMethod($t).Invoke($null, @($op)); $task.Wait(-1) | Out-Null; $task.Result }
$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if ($engine -eq $null) { [Console]::Error.WriteLine('nolang'); exit 3 }
$file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($env:DAYLINE_PHOTO)) ([Windows.Storage.StorageFile])
$stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
$bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
$result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
$result.Lines | ForEach-Object { $_.Text }
";

        const string MacScript = @"
use framework ""Foundation""
use framework ""Vision""
use scripting additions
on run argv
  set u to current application's NSURL's fileURLWithPath:(item 1 of argv)
  set handler to current application's VNImageRequestHandler's alloc()'s initWithURL:u options:(current application's NSDictionary's dictionary())
  set req to current application's VNRecognizeTextRequest's alloc()'s init()
  req's setRecognitionLevel:(current application's VNRequestTextRecognitionLevelAccurate)
  req's setUsesLanguageCorrection:true
  handler's performRequests:{req} |error|:(missing value)
  set found to {}
  repeat with o in (req's results() as list)
    set end of found to (((o's topCandidates:1)'s firstObject())'s |string|()) as text
  end repeat
  set AppleScript's text item delimiters to linefeed
  return found as text
end run
";

        // One string per line of text, top to bottom.
        public static async Task<List<string>> ReadFile(string path)
        {
            if (!Available) throw new InvalidOperationException("Reading text from photos needs Windows 10 or later, or a Mac.");
            ProcessStartInfo info;
            if (OperatingSystem.IsWindows())
            {
                info = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
                foreach (string a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", WindowsScript }) info.ArgumentList.Add(a);
                info.Environment["DAYLINE_PHOTO"] = Path.GetFullPath(path);
            }
            else
            {
                info = new ProcessStartInfo("osascript") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
                foreach (string a in new[] { "-l", "AppleScript", "-e", MacScript, Path.GetFullPath(path) }) info.ArgumentList.Add(a);
            }
            using (Process p = Process.Start(info))
            {
                Task<string> output = p.StandardOutput.ReadToEndAsync(), errors = p.StandardError.ReadToEndAsync();
                await p.WaitForExitAsync();
                string err = await errors;
                if (p.ExitCode == 3 || err.Contains("nolang")) throw new InvalidOperationException("Windows has no text-reading language installed. Add one in Settings, Time & language, Language.");
                if (p.ExitCode != 0) throw new InvalidOperationException("The system couldn't read that picture.");
                return (await output).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();
            }
        }

        // A pasted screenshot: saved to a temporary file just long enough to read it.
        public static async Task<List<string>> ReadImage(Bitmap image)
        {
            string temp = Path.Combine(Path.GetTempPath(), "dayline-photo-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                image.Save(temp);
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
