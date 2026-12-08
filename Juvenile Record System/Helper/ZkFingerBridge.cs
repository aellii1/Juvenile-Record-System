using System;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Juvenile_Record_System.Helpers
{
    internal sealed class ZkFingerReply
    {
        public bool connected { get; set; }
        public string product { get; set; }
        public string image { get; set; }
        public string template { get; set; }
        public string error { get; set; }
    }

    internal static class ZkFingerBridge
    {
        private static readonly SemaphoreSlim Device = new SemaphoreSlim(1);
        internal static bool Enabled => !string.Equals(ConfigurationManager.AppSettings["FingerprintProvider"], "AS608", StringComparison.OrdinalIgnoreCase);

        internal static async Task<ZkFingerReply> ReadAsync(string operation, string workerPath, bool local)
        {
            if (!local) throw new FingerprintException("Run the site on the Windows PC with the USB reader.");
            if (!File.Exists(workerPath)) throw new FingerprintException("Build the whole solution to install ZkFingerWorker.exe.");
            if (!Device.Wait(0)) throw new FingerprintException("The scanner is busy. Wait for the current scan to finish.");

            try
            {
                string pipeName = "JRS-ZkFinger-" + Guid.NewGuid().ToString("N");
                var rules = new PipeSecurity();
                using (var identity = WindowsIdentity.GetCurrent())
                    rules.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.FullControl, AccessControlType.Allow));

                using (var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, rules))
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
                {
                    string sdk = (ConfigurationManager.AppSettings["ZkFingerSdkPath"] ?? "").Trim();
                    var start = new ProcessStartInfo(workerPath, operation + " \"\" " + pipeName)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        WorkingDirectory = File.Exists(sdk) ? Path.GetDirectoryName(Path.GetFullPath(sdk)) : Path.GetDirectoryName(workerPath)
                    };
                    start.EnvironmentVariables["JRS_ZKFINGER_SDK"] = sdk;
                    using (var process = Process.Start(start))
                    {
                        if (process == null) throw new FingerprintException("Could not start the scanner helper.");
                        try
                        {
                            var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
                            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
                            var response = ReadReplyAsync(pipe, timeout.Token);
                            while (!response.IsCompleted && !process.HasExited && !timeout.IsCancellationRequested)
                                await Task.WhenAny(response, Task.Delay(100));

                            if (!response.IsCompleted)
                                await Task.WhenAny(response, Task.Delay(process.HasExited ? 500 : 0));
                            if (!response.IsCompleted)
                                throw new FingerprintException(timeout.IsCancellationRequested
                                    ? "Scanner timed out. Lift your finger and try again."
                                    : "The scanner helper did not reply. Rebuild the solution and check the SDK installation.");

                            var reply = await response;
                            if (reply == null) throw new FingerprintException("The scanner returned an empty reply.");
                            if (!string.IsNullOrWhiteSpace(reply.error)) throw new FingerprintException(reply.error);
                            return reply;
                        }
                        finally
                        {
                            if (!process.WaitForExit(1000))
                            {
                                try { process.Kill(); }
                                catch (InvalidOperationException) when (process.HasExited) { }
                                process.WaitForExit(1000);
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException) { throw new FingerprintException("Scanner timed out. Try again."); }
            catch (System.ComponentModel.Win32Exception) { throw new FingerprintException("The scanner helper could not start. Check its build and the Windows SDK runtime."); }
            catch (IOException) { throw new FingerprintException("The scanner helper disconnected. Try again."); }
            catch (ArgumentException) { throw new FingerprintException("The scanner helper returned an invalid reply. Rebuild the solution."); }
            catch (InvalidOperationException) { throw new FingerprintException("The scanner helper returned an invalid reply. Rebuild the solution."); }
            finally { Device.Release(); }
        }

        private static async Task<ZkFingerReply> ReadReplyAsync(NamedPipeServerStream pipe, CancellationToken token)
        {
            await pipe.WaitForConnectionAsync(token);
            using (var reader = new StreamReader(pipe))
            {
                string json = await reader.ReadToEndAsync();
                return new JavaScriptSerializer { MaxJsonLength = 10000000 }.Deserialize<ZkFingerReply>(json);
            }
        }
    }
}
