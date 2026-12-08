using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace Juvenile_Record_System.ZkFingerWorker
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 3)
                {
                    using (var pipe = new NamedPipeClientStream(".", args[2], PipeDirection.Out))
                    {
                        pipe.Connect(5000);
                        using (var writer = new StreamWriter(pipe, new UTF8Encoding(false)))
                            return Run(args[0], args[1], writer, true);
                    }
                }
                bool hasCommand = args.Length > 0 && (args[0] == "connect" || args[0] == "capture");
                if (args.Length > 2 || (args.Length == 2 && !hasCommand))
                    throw new ArgumentException("Use connect or capture, followed by an optional SDK DLL path.");
                string command = hasCommand ? args[0] : "connect";
                string configured = args.Length == 2 ? args[1] : args.Length == 1 && !hasCommand ? args[0] : "";
                return Run(command, configured, Console.Out, false);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetBaseException().Message);
                return 1;
            }
        }

        private static int Run(string command, string configured, TextWriter output, bool webRequest)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 10000000 };
            try
            {
                if (command != "connect" && command != "capture") throw new ArgumentException("Unknown scanner command.");
                var type = Assembly.LoadFrom(ResolveSdk(string.IsNullOrWhiteSpace(configured) ? Environment.GetEnvironmentVariable("JRS_ZKFINGER_SDK") ?? "" : configured)).GetType("libzkfpcsharp.zkfp2", true);
                var result = ZkFingerReader.Read(type, command, Png);
                output.Write(serializer.Serialize(result));
                return 0;
            }
            catch (Exception ex)
            {
                if (!webRequest) throw;
                output.Write(serializer.Serialize(new { error = ex.GetBaseException().Message }));
                return 1;
            }
        }

        private static string ResolveSdk(string configured)
        {
            // Resolve the Windows directory in the reader worker's bitness.
            // The ASP.NET host and the vendor driver may have different architectures.
            string path = configured.Trim().Trim('"');
            if (path.Length == 0)
            {
                var folder = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
                    ? Environment.SpecialFolder.SystemX86 : Environment.SpecialFolder.System;
                path = Path.Combine(Environment.GetFolderPath(folder), "libzkfpcsharp.dll");
            }
            path = Path.GetFullPath(path);
            if (!File.Exists(path))
                throw new FileNotFoundException("SDK DLL not found at " + path +
                    ". Install ZKFinger SDK 5.x or ZKOnline SDK 5.x, or set ZkFingerSdkPath to the installed DLL.");
            return path;
        }

        private static string Png(byte[] pixels, int width, int height)
        {
            using (var bmp = new Bitmap(width, height, PixelFormat.Format8bppIndexed))
            using (var stream = new MemoryStream())
            {
                var palette = bmp.Palette;
                for (int i = 0; i < 256; i++) palette.Entries[i] = Color.FromArgb(i, i, i);
                bmp.Palette = palette;
                var data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, bmp.PixelFormat);
                try
                {
                    for (int row = 0; row < height; row++)
                        Marshal.Copy(pixels, row * width, IntPtr.Add(data.Scan0, row * data.Stride), width);
                }
                finally { bmp.UnlockBits(data); }
                bmp.Save(stream, ImageFormat.Png);
                return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
            }
        }
    }
}
