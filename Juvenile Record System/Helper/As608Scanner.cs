using System;
using System.Collections.Generic;
using System.Configuration;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace Juvenile_Record_System.Helpers
{
    /// <summary>
    /// Error with a message that is safe to show to the officer using the page.
    /// </summary>
    public class FingerprintException : Exception
    {
        public FingerprintException(string message) : base(message) { }
        public FingerprintException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Driver for the AS608 optical fingerprint sensor (also works with R307 / ZFM-20 / FPM10A,
    /// which use the same protocol) connected to the laptop through a CH340 USB-to-TTL adapter.
    ///
    /// The adapter shows up as a COM port, so the web app talks to the sensor directly with
    /// System.IO.Ports.SerialPort. No Arduino and no extra NuGet package are needed.
    ///
    /// Always use the sensor through As608Scanner.Use(...) so only one request talks to it at a time:
    ///     var count = As608Scanner.Use(s => s.TemplateCount());
    ///
    /// Settings (Web.config appSettings):
    ///     FingerprintComPort   "auto" (default) or a fixed port like "COM5"
    ///     FingerprintBaudRate  57600 (the AS608 factory default)
    /// </summary>
    public sealed class As608Scanner : IDisposable
    {
        // Packet identifiers
        private const byte PidCommand = 0x01;
        private const byte PidData = 0x02;
        private const byte PidAck = 0x07;
        private const byte PidEndData = 0x08;

        // Instruction codes
        private const byte CmdGenImg = 0x01;
        private const byte CmdImg2Tz = 0x02;
        private const byte CmdMatch = 0x03;
        private const byte CmdSearch = 0x04;
        private const byte CmdRegModel = 0x05;
        private const byte CmdStore = 0x06;
        private const byte CmdUpChar = 0x08;
        private const byte CmdDownChar = 0x09;
        private const byte CmdUpImage = 0x0A;
        private const byte CmdReadSysPara = 0x0F;
        private const byte CmdVfyPwd = 0x13;
        private const byte CmdTemplateNum = 0x1D;
        private const byte CmdReadIndexTable = 0x1F;

        // Confirmation codes
        private const byte CodeOk = 0x00;
        private const byte CodeNoFinger = 0x02;
        private const byte CodeNoMatch = 0x08;
        private const byte CodeNotFound = 0x09;
        private const byte CodeEnrollMismatch = 0x0A;

        /// <summary>Raw image size of the AS608 (4-bit grayscale, two pixels per byte).</summary>
        public const int ImageWidth = 256;
        public const int ImageHeight = 288;

        private static readonly object DeviceLock = new object();
        private static string _lastWorkingPort;

        private readonly SerialPort _port;
        private int _packetSize = 128;

        public string PortName { get { return _port.PortName; } }

        /// <summary>How many fingerprints the sensor's own memory can hold (usually 300).</summary>
        public int LibrarySize { get; private set; } = 300;

        private As608Scanner(SerialPort port)
        {
            _port = port;
        }

        // ------------------------------------------------------------------
        // Connecting
        // ------------------------------------------------------------------

        /// <summary>
        /// Opens the scanner, runs the action, then closes the COM port again (so tools like
        /// SFGDemo can still use it). Calls from different requests wait for each other.
        /// </summary>
        public static T Use<T>(Func<As608Scanner, T> action)
        {
            lock (DeviceLock)
            {
                try
                {
                    using (var scanner = Connect())
                    {
                        return action(scanner);
                    }
                }
                catch (FingerprintException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException || ex is TimeoutException ||
                                           ex is InvalidOperationException || ex is UnauthorizedAccessException)
                {
                    _lastWorkingPort = null;
                    throw new FingerprintException(
                        "Lost connection to the fingerprint scanner. Check the USB cable and try again.", ex);
                }
            }
        }

        private static As608Scanner Connect()
        {
            string configured = (ConfigurationManager.AppSettings["FingerprintComPort"] ?? "auto").Trim();
            int baudRate;
            if (!int.TryParse(ConfigurationManager.AppSettings["FingerprintBaudRate"], out baudRate))
            {
                baudRate = 57600;
            }

            var candidates = new List<string>();
            if (configured.Length > 0 && !configured.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(configured);
            }
            else
            {
                if (_lastWorkingPort != null) candidates.Add(_lastWorkingPort);
                candidates.AddRange(FindCandidatePorts().Where(p => p != _lastWorkingPort));
            }

            if (candidates.Count == 0)
            {
                throw new FingerprintException(
                    "No COM port found. Plug in the CH340 USB adapter and install its driver.");
            }

            string busyPort = null;
            foreach (string name in candidates)
            {
                bool wasBusy;
                As608Scanner scanner = TryOpen(name, baudRate, out wasBusy);
                if (scanner != null)
                {
                    _lastWorkingPort = name;
                    return scanner;
                }
                if (wasBusy) busyPort = name;
            }

            _lastWorkingPort = null;
            if (busyPort != null)
            {
                throw new FingerprintException(busyPort + " is being used by another program. " +
                    "Close SFGDemo, the Arduino Serial Monitor or any other tool using the scanner, then try again.");
            }
            throw new FingerprintException("The fingerprint scanner did not respond on " +
                string.Join(", ", candidates) + ". Check the wiring (sensor TX to adapter RX, sensor RX to adapter TX) and power.");
        }

        private static As608Scanner TryOpen(string portName, int baudRate, out bool wasBusy)
        {
            wasBusy = false;
            SerialPort port = null;
            try
            {
                port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
                {
                    ReadTimeout = 800,
                    WriteTimeout = 800,
                    ReadBufferSize = 65536
                };
                port.Open();
                Thread.Sleep(50);
                port.DiscardInBuffer();

                var scanner = new As608Scanner(port);
                if (scanner.VerifyPassword())
                {
                    scanner.ReadSystemParameters();
                    port.ReadTimeout = 3000;
                    return scanner;
                }
            }
            catch (UnauthorizedAccessException)
            {
                wasBusy = true;
            }
            catch (Exception ex) when (ex is IOException || ex is TimeoutException ||
                                       ex is InvalidOperationException || ex is ArgumentException ||
                                       ex is FingerprintException)
            {
                // Not the scanner, or nothing connected on this port. Try the next one.
            }

            if (port != null) port.Dispose();
            return null;
        }

        /// <summary>
        /// Lists COM ports, putting CH340 / USB-serial adapters first and skipping Bluetooth ports
        /// (those can hang for a long time when opened).
        /// </summary>
        private static List<string> FindCandidatePorts()
        {
            var friendlyNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                {
                    foreach (ManagementBaseObject device in searcher.Get())
                    {
                        string deviceName = device["Name"] as string;
                        if (deviceName == null) continue;
                        Match m = Regex.Match(deviceName, @"\((COM\d+)\)");
                        if (m.Success) friendlyNames[m.Groups[1].Value] = deviceName;
                    }
                }
            }
            catch (Exception)
            {
                // WMI not available: fall back to the plain port list.
            }

            Func<string, string> friendly = p => friendlyNames.ContainsKey(p) ? friendlyNames[p] : "";

            return SerialPort.GetPortNames()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(p => friendly(p).IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) < 0)
                .OrderBy(p => Regex.IsMatch(friendly(p), "CH340|CH341|USB-SERIAL|USB Serial", RegexOptions.IgnoreCase) ? 0 : 1)
                .ThenBy(p => p)
                .ToList();
        }

        public void Dispose()
        {
            try
            {
                if (_port.IsOpen) _port.Close();
            }
            catch (IOException)
            {
                // Adapter was unplugged; nothing left to close.
            }
            _port.Dispose();
        }

        // ------------------------------------------------------------------
        // Basic sensor commands
        // ------------------------------------------------------------------

        public bool VerifyPassword()
        {
            return Command(CmdVfyPwd, 0x00, 0x00, 0x00, 0x00)[0] == CodeOk;
        }

        private void ReadSystemParameters()
        {
            byte[] reply = Command(CmdReadSysPara);
            if (reply[0] != CodeOk || reply.Length < 17) return;

            int librarySize = (reply[5] << 8) | reply[6];
            if (librarySize > 0 && librarySize <= 3000) LibrarySize = librarySize;

            int packetSizeCode = reply[14]; // 0=32, 1=64, 2=128, 3=256 bytes
            if (packetSizeCode <= 3) _packetSize = 32 << packetSizeCode;
        }

        /// <summary>Number of fingerprints stored in the sensor's own memory.</summary>
        public int TemplateCount()
        {
            byte[] reply = Command(CmdTemplateNum);
            return reply[0] == CodeOk && reply.Length >= 3 ? (reply[1] << 8) | reply[2] : 0;
        }

        /// <summary>Takes one picture. Returns true if a finger was on the glass.</summary>
        public bool TryCaptureImage()
        {
            return Command(CmdGenImg)[0] == CodeOk;
        }

        /// <summary>Waits until a finger is placed on the scanner and captures its image.</summary>
        public void WaitForFinger(TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (TryCaptureImage()) return;
                Thread.Sleep(50);
            }
            throw new FingerprintException("No finger detected. Place the finger flat on the scanner and try again.");
        }

        /// <summary>Waits until the finger is lifted off the scanner.</summary>
        public void WaitForFingerRemoved(TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (Command(CmdGenImg)[0] == CodeNoFinger) return;
                Thread.Sleep(50);
            }
            throw new FingerprintException("Please lift your finger off the scanner, then scan again.");
        }

        /// <summary>Turns the last captured image into fingerprint features in buffer 1 or 2.</summary>
        public void ImageToFeatures(byte bufferId)
        {
            byte code = Command(CmdImg2Tz, bufferId)[0];
            switch (code)
            {
                case CodeOk:
                    return;
                case 0x06:
                    throw new FingerprintException("The fingerprint image is too smudged. Wipe the glass and the finger, then try again.");
                case 0x07:
                    throw new FingerprintException("Not enough detail in the fingerprint. Press the finger flat so it covers the glass.");
                case 0x15:
                    throw new FingerprintException("No clear fingerprint image. Try again.");
                default:
                    throw new FingerprintException("Could not read the fingerprint (code 0x" + code.ToString("X2") + "). Try again.");
            }
        }

        /// <summary>Combines buffers 1 and 2 (two scans of the same finger) into one template.</summary>
        public void CombineScans()
        {
            byte code = Command(CmdRegModel)[0];
            if (code == CodeEnrollMismatch)
            {
                throw new FingerprintException("The two scans don't match. Use the same finger both times and scan again.");
            }
            if (code != CodeOk)
            {
                throw new FingerprintException("Could not combine the scans (code 0x" + code.ToString("X2") + "). Scan again.");
            }
        }

        /// <summary>Copies the template in buffer 1 or 2 from the sensor to the computer.</summary>
        public byte[] DownloadTemplateFromSensor(byte bufferId)
        {
            byte code = Command(CmdUpChar, bufferId)[0];
            if (code != CodeOk)
            {
                throw new FingerprintException("Could not read the fingerprint template from the scanner (code 0x" + code.ToString("X2") + ").");
            }
            return ReadDataPackets();
        }

        /// <summary>Copies a template saved on the computer back into buffer 1 or 2 of the sensor.</summary>
        public void UploadTemplateToSensor(byte bufferId, byte[] template)
        {
            if (template == null || template.Length == 0) throw new ArgumentException("Template is empty.", "template");

            byte code = Command(CmdDownChar, bufferId)[0];
            if (code != CodeOk)
            {
                throw new FingerprintException("The scanner refused the fingerprint template (code 0x" + code.ToString("X2") + ").");
            }
            for (int offset = 0; offset < template.Length; offset += _packetSize)
            {
                int count = Math.Min(_packetSize, template.Length - offset);
                var chunk = new byte[count];
                Buffer.BlockCopy(template, offset, chunk, 0, count);
                bool last = offset + count >= template.Length;
                SendPacket(last ? PidEndData : PidData, chunk);
            }
            Thread.Sleep(20);
        }

        /// <summary>
        /// Downloads the last captured fingerprint picture (raw 4-bit, 256 x 288).
        /// Takes a few seconds at 57600 baud. Use ImageToPng to turn it into a picture.
        /// </summary>
        public byte[] DownloadImage()
        {
            byte code = Command(CmdUpImage)[0];
            if (code != CodeOk)
            {
                throw new FingerprintException("Could not read the fingerprint image (code 0x" + code.ToString("X2") + ").");
            }
            return ReadDataPackets();
        }

        /// <summary>Compares buffer 1 with buffer 2. Returns the match score (0 = no match).</summary>
        public int CompareBuffers()
        {
            byte[] reply = Command(CmdMatch);
            if (reply[0] == CodeOk && reply.Length >= 3) return (reply[1] << 8) | reply[2];
            if (reply[0] == CodeNoMatch) return 0;
            throw new FingerprintException("Fingerprint comparison failed (code 0x" + reply[0].ToString("X2") + ").");
        }

        /// <summary>
        /// Searches the sensor's own memory for the template in the given buffer.
        /// Returns the slot number, or null if no stored fingerprint matches.
        /// </summary>
        public int? SearchSensorMemory(byte bufferId, out int score)
        {
            byte[] reply = Command(CmdSearch, bufferId, 0x00, 0x00,
                (byte)(LibrarySize >> 8), (byte)(LibrarySize & 0xFF));
            score = 0;
            if (reply[0] == CodeOk && reply.Length >= 5)
            {
                score = (reply[3] << 8) | reply[4];
                return (reply[1] << 8) | reply[2];
            }
            if (reply[0] == CodeNotFound) return null;
            throw new FingerprintException("Fingerprint search failed (code 0x" + reply[0].ToString("X2") + ").");
        }

        /// <summary>Saves the template in the given buffer into a slot of the sensor's memory.</summary>
        public void StoreInSensorMemory(byte bufferId, int slot)
        {
            byte code = Command(CmdStore, bufferId, (byte)(slot >> 8), (byte)(slot & 0xFF))[0];
            if (code != CodeOk)
            {
                throw new FingerprintException("Could not save the fingerprint on the scanner (code 0x" + code.ToString("X2") + ").");
            }
        }

        /// <summary>Returns the first empty slot in the sensor's memory, or -1 if it is full.</summary>
        public int FindFreeSlot()
        {
            for (int tablePage = 0; tablePage * 256 < LibrarySize; tablePage++)
            {
                byte[] reply = Command(CmdReadIndexTable, (byte)tablePage);
                if (reply[0] != CodeOk) break;
                for (int i = 0; i < 32 && i + 1 < reply.Length; i++)
                {
                    byte bits = reply[i + 1];
                    for (int bit = 0; bit < 8; bit++)
                    {
                        int slot = tablePage * 256 + i * 8 + bit;
                        if (slot >= LibrarySize) return -1;
                        if ((bits & (1 << bit)) == 0) return slot;
                    }
                }
            }
            return -1;
        }

        // ------------------------------------------------------------------
        // Ready-made helpers for the other modules (e.g. Authenticate Offender)
        // ------------------------------------------------------------------

        /// <summary>Compares two saved templates. Returns a score; about 50 or more usually means the same finger.</summary>
        public int CompareTemplates(byte[] templateA, byte[] templateB)
        {
            UploadTemplateToSensor(1, templateA);
            UploadTemplateToSensor(2, templateB);
            return CompareBuffers();
        }

        /// <summary>Scans a live finger and compares it with a saved template. Returns the score.</summary>
        public int ScanAndCompare(byte[] savedTemplate, TimeSpan timeout)
        {
            WaitForFinger(timeout);
            ImageToFeatures(1);
            UploadTemplateToSensor(2, savedTemplate);
            return CompareBuffers();
        }

        /// <summary>Saves a template into the sensor's memory and returns the slot number used.</summary>
        public int SaveTemplateInSensor(byte[] template)
        {
            int slot = FindFreeSlot();
            if (slot < 0) throw new FingerprintException("The scanner's memory is full.");
            UploadTemplateToSensor(1, template);
            StoreInSensorMemory(1, slot);
            return slot;
        }

        /// <summary>Scans a live finger and looks for it in the sensor's memory. Returns the slot or null.</summary>
        public int? ScanAndSearchSensor(TimeSpan timeout, out int score)
        {
            WaitForFinger(timeout);
            ImageToFeatures(1);
            return SearchSensorMemory(1, out score);
        }

        // ------------------------------------------------------------------
        // Image conversion
        // ------------------------------------------------------------------

        /// <summary>Converts the raw image from DownloadImage into a PNG file.</summary>
        public static byte[] ImageToPng(byte[] raw)
        {
            if (raw == null || raw.Length == 0) return null;

            int width = ImageWidth;
            int height = raw.Length * 2 / width;
            if (height <= 0) return null;

            using (var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            {
                BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height),
                    ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                try
                {
                    var row = new byte[data.Stride];
                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            int index = y * width + x;
                            byte packed = raw[index / 2];
                            int level = (index % 2 == 0) ? (packed >> 4) : (packed & 0x0F);
                            byte gray = (byte)(level * 17);
                            row[x * 3] = gray;
                            row[x * 3 + 1] = gray;
                            row[x * 3 + 2] = gray;
                        }
                        Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), data.Stride);
                    }
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }

                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, ImageFormat.Png);
                    return stream.ToArray();
                }
            }
        }

        // ------------------------------------------------------------------
        // Packet layer
        // Packet: EF 01 | FF FF FF FF (address) | PID | length (2) | content | checksum (2)
        // ------------------------------------------------------------------

        private byte[] Command(byte instruction, params byte[] parameters)
        {
            var content = new byte[1 + parameters.Length];
            content[0] = instruction;
            Buffer.BlockCopy(parameters, 0, content, 1, parameters.Length);

            SendPacket(PidCommand, content);
            Packet reply = ReadPacket();
            if (reply.Pid != PidAck || reply.Content.Length < 1)
            {
                throw new FingerprintException("Unexpected reply from the fingerprint scanner.");
            }
            return reply.Content;
        }

        private void SendPacket(byte pid, byte[] content)
        {
            int length = content.Length + 2;
            var packet = new byte[9 + length];
            packet[0] = 0xEF;
            packet[1] = 0x01;
            packet[2] = 0xFF;
            packet[3] = 0xFF;
            packet[4] = 0xFF;
            packet[5] = 0xFF;
            packet[6] = pid;
            packet[7] = (byte)(length >> 8);
            packet[8] = (byte)(length & 0xFF);
            Buffer.BlockCopy(content, 0, packet, 9, content.Length);

            int sum = pid + (length >> 8) + (length & 0xFF);
            foreach (byte b in content) sum += b;
            packet[9 + content.Length] = (byte)((sum >> 8) & 0xFF);
            packet[10 + content.Length] = (byte)(sum & 0xFF);

            _port.Write(packet, 0, packet.Length);
        }

        private Packet ReadPacket()
        {
            // Find the 0xEF 0x01 header, skipping any stray bytes.
            int previous = -1;
            int skipped = 0;
            while (true)
            {
                int current = _port.ReadByte();
                if (current < 0) throw new IOException("COM port closed.");
                if (previous == 0xEF && current == 0x01) break;
                previous = current;
                if (++skipped > 4096) throw new FingerprintException("Garbled data from the fingerprint scanner. Check the baud rate.");
            }

            byte[] head = ReadExact(7); // address (4), PID (1), length (2)
            byte pid = head[4];
            int length = (head[5] << 8) | head[6];
            if (length < 2 || length > 1024)
            {
                throw new FingerprintException("Garbled data from the fingerprint scanner.");
            }

            byte[] body = ReadExact(length);
            var content = new byte[length - 2];
            Buffer.BlockCopy(body, 0, content, 0, content.Length);

            int expected = (body[length - 2] << 8) | body[length - 1];
            int sum = pid + head[5] + head[6];
            foreach (byte b in content) sum += b;
            if ((sum & 0xFFFF) != expected)
            {
                throw new FingerprintException("Data from the fingerprint scanner was corrupted. Try again.");
            }

            return new Packet { Pid = pid, Content = content };
        }

        private byte[] ReadDataPackets()
        {
            using (var stream = new MemoryStream())
            {
                while (true)
                {
                    Packet packet = ReadPacket();
                    if (packet.Pid != PidData && packet.Pid != PidEndData)
                    {
                        throw new FingerprintException("Unexpected data from the fingerprint scanner.");
                    }
                    stream.Write(packet.Content, 0, packet.Content.Length);
                    if (packet.Pid == PidEndData) return stream.ToArray();
                }
            }
        }

        private byte[] ReadExact(int count)
        {
            var buffer = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int read = _port.Read(buffer, offset, count - offset);
                if (read <= 0) throw new IOException("COM port closed.");
                offset += read;
            }
            return buffer;
        }

        private sealed class Packet
        {
            public byte Pid;
            public byte[] Content;
        }
    }
}
