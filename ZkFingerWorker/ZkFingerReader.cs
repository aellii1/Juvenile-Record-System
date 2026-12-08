using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace Juvenile_Record_System.ZkFingerWorker
{
    internal static class ZkFingerReader
    {
        internal static object Read(Type type, string command, Func<byte[], int, int, string> encodeImage)
        {
            var init = Method(type, "Init");
            var terminate = Method(type, "Terminate");
            var count = Method(type, "GetDeviceCount");
            var open = Method(type, "OpenDevice", typeof(int));
            var close = Method(type, "CloseDevice", typeof(IntPtr));
            int initStatus = (int)init.Invoke(null, null);
            if (initStatus != 1) Check("Init", initStatus); // 1 = already initialized in this worker.
            try
            {
                int devices = (int)count.Invoke(null, null);
                if (devices < 0) Check("GetDeviceCount", devices);
                if (devices == 0) throw new InvalidOperationException("No reader found. Check USB and driver installation.");
                var device = (IntPtr)open.Invoke(null, new object[] { 0 });
                if (device == IntPtr.Zero) throw new InvalidOperationException("Reader could not open. Close the seller's demo and reconnect.");
                try
                {
                    if (command == "connect") return new { connected = true, product = ProductName(type, device) };
                    return Capture(type, device, encodeImage);
                }
                finally { Check("CloseDevice", close.Invoke(null, new object[] { device })); }
            }
            finally { Check("Terminate", terminate.Invoke(null, null)); }
        }

        private static MethodInfo Method(Type type, string name, params Type[] args)
        {
            return type.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, args, null)
                ?? throw new MissingMethodException("Seller SDK does not expose the expected zkfp2." + name + " signature.");
        }

        private static void Check(string operation, object status)
        {
            if (status == null) return; // Older wrappers may expose void cleanup calls.
            int code = (int)status;
            if (code == 0) return;
            string reason;
            switch (code)
            {
                case -1: case -2: reason = "Verify the SDK installation and x86/x64 setting."; break;
                case -3: reason = "No device connected. Check the USB connection."; break;
                case -4: reason = "This device does not support the requested operation."; break;
                case -5: reason = "The SDK rejected a parameter."; break;
                case -6: case -25: reason = "Close other scanner applications and reconnect the reader."; break;
                case -7: case -23: case -24: reason = "The reader is unavailable. Reconnect it."; break;
                case -9: reason = "Could not extract a template. Lift and reposition the finger, then rescan."; break;
                case -10: case -18: reason = "Capture stopped. Start a new scan."; break;
                case -11: reason = "The SDK reported insufficient memory."; break;
                default: reason = "Check the reader and retry."; break;
            }
            throw new InvalidOperationException(operation + " returned SDK code " + code + ". " + reason);
        }

        private static string ProductName(Type type, IntPtr device)
        {
            var get = Method(type, "GetParameters", typeof(IntPtr), typeof(int), typeof(byte[]), typeof(int).MakeByRefType());
            var bytes = new byte[256];
            object[] args = { device, 1102, bytes, bytes.Length };
            int status = (int)get.Invoke(null, args);
            if (status == -4 || status == -5) return null; // Some devices omit this optional field.
            Check("GetParameters(1102)", status);
            int length = (int)args[3];
            if (length < 1 || length > bytes.Length) return null;
            int zero = Array.IndexOf(bytes, (byte)0, 0, length);
            return Encoding.Default.GetString(bytes, 0, zero < 0 ? length : zero).Trim();
        }

        private static int Dimension(MethodInfo get, IntPtr device, int parameter)
        {
            var bytes = new byte[4];
            object[] args = { device, parameter, bytes, bytes.Length };
            Check("GetParameters", get.Invoke(null, args));
            int n = BitConverter.ToInt32(bytes, 0);
            if ((int)args[3] != 4 || n <= 0 || n > 2048)
                throw new InvalidDataException("Reader returned an unsupported image dimension.");
            return n;
        }

        private static object Capture(Type type, IntPtr device, Func<byte[], int, int, string> encodeImage)
        {
            var byRefInt = typeof(int).MakeByRefType();
            var get = Method(type, "GetParameters", typeof(IntPtr), typeof(int), typeof(byte[]), byRefInt);
            var acquire = Method(type, "AcquireFingerprint", typeof(IntPtr), typeof(byte[]), typeof(byte[]), byRefInt);
            int width = Dimension(get, device, 1), height = Dimension(get, device, 2);
            var pixels = new byte[checked(width * height)];
            var template = new byte[2048]; // Recommended by the v2 guide, section 5.3.8.
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < TimeSpan.FromSeconds(30))
            {
                object[] args = { device, pixels, template, template.Length };
                int status = (int)acquire.Invoke(null, args);
                if (status == 0)
                {
                    int length = (int)args[3];
                    if (length < 1 || length > template.Length) throw new InvalidDataException("Invalid template size from reader.");
                    return new { image = encodeImage(pixels, width, height), template = Convert.ToBase64String(template, 0, length) };
                }
                // -8: frame not captured yet. -12: capture is in progress.
                if (status != -8 && status != -12) Check("AcquireFingerprint", status);
                Thread.Sleep(200);
            }
            throw new TimeoutException("No usable print within 30 seconds. Lift and reposition the finger, then retry.");
        }
    }
}
