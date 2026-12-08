using System;
using System.Collections.Generic;
using System.Configuration;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Web.Mvc;
using Juvenile_Record_System.Helpers;
using Juvenile_Record_System.Models;

namespace Juvenile_Record_System.Controllers
{
    /// <summary>
    /// Module 1: Scan Face ID &amp; Biometrics.
    /// The page itself is Views/Enforcement/ScanBiometrics.cshtml (opened from the sidebar via
    /// Enforcement/ScanBiometrics). This controller does the work behind its buttons:
    ///   - ScannerStatus      is the fingerprint scanner plugged in?
    ///   - ScanSecond        captures a ZKTeco print (AS608 also needs ScanFirst)
    ///   - Submit             saves name + face photo + fingerprint, then opens Authenticate Offender
    ///   - Photo/Fingerprint  show saved images (for the other modules)
    /// </summary>
    [AuthorizeRole("Enforcement Officer", "Enforcement", "Officer", "Review Officer", "Admin", "Administrator")]
    public class ScanBiometricsController : Controller
    {
        private const string PendingKey = "PendingFingerprint";
        private const string ViewPath = "~/Views/Enforcement/ScanBiometrics.cshtml";
        private const int MaxPhotoBytes = 5 * 1024 * 1024;
        private static readonly TimeSpan FingerTimeout = TimeSpan.FromSeconds(15);

        public ActionResult Index()
        {
            return View(ViewPath);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<JsonResult> ScannerStatus(string simulate)
        {
            if (IsSimulation(simulate))
            {
                return Json(new { connected = true, simulated = true, port = "SIMULATED",
                    message = "Test mode: no real scanner is used." });
            }

            try
            {
                if (ZkFingerBridge.Enabled)
                {
                    var reply = await ReadZkFingerAsync("connect");
                    return Json(new { connected = reply.connected, message = reply.product ?? "ZKTeco reader ready." });
                }

                var status = As608Scanner.Use(s => new
                {
                    connected = true,
                    port = s.PortName,
                    message = "Scanner ready on " + s.PortName
                });
                return Json(status);
            }
            catch (FingerprintException ex)
            {
                return Json(new { connected = false, port = (string)null, message = ex.Message });
            }
        }

        // POST: ScanBiometrics/ScanFirst
        // Waits for a finger and reads it into the scanner's buffer 1.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult ScanFirst(string simulate)
        {
            Session.Remove(PendingKey);
            if (ZkFingerBridge.Enabled)
                return Json(new { ok = false, message = "ZKTeco capture uses one scan." });
            if (IsSimulation(simulate))
            {
                Thread.Sleep(1200);
                return Json(new { ok = true, message = "First scan done (test mode)." });
            }

            try
            {
                As608Scanner.Use(s =>
                {
                    s.WaitForFinger(FingerTimeout);
                    s.ImageToFeatures(1);
                    return true;
                });
                return Json(new { ok = true, message = "First scan done. Lift the finger, then place the same finger again." });
            }
            catch (FingerprintException ex)
            {
                return Json(new { ok = false, message = ex.Message });
            }
        }

        // POST: ScanBiometrics/ScanSecond
        // Capture with ZKTeco, or complete the existing two-scan AS608 flow.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AsyncTimeout(55000)]
        public async Task<JsonResult> ScanSecond(string finger, string simulate)
        {
            Session.Remove(PendingKey);
            if (!ScanBiometricsForm.Fingers.Contains(finger)) finger = "Right Index Finger";

            if (IsSimulation(simulate))
            {
                Thread.Sleep(1500);
                var fakeTemplate = new byte[512];
                using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(fakeTemplate);
                var fake = new PendingFingerprint
                {
                    Token = Guid.NewGuid().ToString("N"),
                    Finger = finger,
                    Template = fakeTemplate,
                    Simulated = true,
                    ImagePng = SimulatedFingerprintPng()
                };
                Session[PendingKey] = fake;
                return Json(new { ok = true, token = fake.Token, finger = fake.Finger,
                    image = ToDataUrl(fake.ImagePng, "image/png"), message = "Captured Successfully (test mode)" });
            }

            bool includeImage = !string.Equals(ConfigurationManager.AppSettings["FingerprintUploadImage"], "false",
                StringComparison.OrdinalIgnoreCase);

            try
            {
                PendingFingerprint pending;
                if (ZkFingerBridge.Enabled)
                {
                    var reply = await ReadZkFingerAsync("capture");
                    pending = ZkFingerCapture(finger, reply, includeImage);
                }
                else pending = As608Scanner.Use(s =>
                {
                    s.WaitForFingerRemoved(FingerTimeout);
                    s.WaitForFinger(FingerTimeout);
                    s.ImageToFeatures(2);
                    s.CombineScans();
                    byte[] template = s.DownloadTemplateFromSensor(1);
                    byte[] png = includeImage ? As608Scanner.ImageToPng(s.DownloadImage()) : null;

                    return new PendingFingerprint
                    {
                        Token = Guid.NewGuid().ToString("N"),
                        Finger = finger,
                        Template = template,
                        ImagePng = png
                    };
                });

                Session[PendingKey] = pending;
                return Json(new
                {
                    ok = true,
                    token = pending.Token,
                    finger = pending.Finger,
                    image = ToDataUrl(pending.ImagePng, "image/png"),
                    message = "Captured Successfully"
                });
            }
            catch (FingerprintException ex)
            {
                return Json(new { ok = false, message = ex.Message });
            }
        }

        // POST: ScanBiometrics/ClearFingerprint
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult ClearFingerprint()
        {
            Session.Remove(PendingKey);
            return Json(new { ok = true });
        }

        // POST: ScanBiometrics/Submit
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Submit(string fullName, DateTime? birthDate, string gender, string facePhoto, string fingerprintToken)
        {
            var pending = Session[PendingKey] as PendingFingerprint;
            var form = new ScanBiometricsForm
            {
                FullName = fullName,
                BirthDate = birthDate,
                Gender = gender,
                FacePhoto = facePhoto
            };

            // Keep a fingerprint that is still valid so the officer doesn't need to scan again.
            bool fingerprintOk = pending != null && !string.IsNullOrEmpty(fingerprintToken) && pending.Token == fingerprintToken;
            if (fingerprintOk)
            {
                form.FingerprintToken = pending.Token;
                form.FingerprintImage = ToDataUrl(pending.ImagePng, "image/png");
                form.Finger = pending.Finger;
            }

            fullName = (fullName ?? "").Trim();
            if (fullName.Length == 0) form.Errors.Add("Enter the full legal name.");
            else if (fullName.Length > 100) form.Errors.Add("The full name is too long (100 characters max).");

            if (birthDate == null) form.Errors.Add("Enter the date of birth.");
            else if (birthDate.Value.Date > DateTime.Today || birthDate.Value.Year < 1900) form.Errors.Add("The date of birth is not valid.");

            if (gender != "Male" && gender != "Female") gender = null;

            byte[] photoBytes;
            string photoType;
            if (!TryReadDataUrl(facePhoto, out photoBytes, out photoType))
            {
                form.Errors.Add("Capture or upload a face photo.");
                form.FacePhoto = null;
            }
            else if (photoBytes.Length > MaxPhotoBytes)
            {
                form.Errors.Add("The face photo is too large (5 MB max).");
                form.FacePhoto = null;
            }

            if (!fingerprintOk) form.Errors.Add("Scan the fingerprint.");
            else if (pending.Simulated) form.Errors.Add("Capture a real fingerprint before submitting.");

            if (form.Errors.Count > 0)
            {
                return View(ViewPath, form);
            }

            int? userId = Session["UserId"] != null ? Convert.ToInt32(Session["UserId"]) : (int?)null;
            var capture = new BiometricCapture
            {
                FullName = fullName,
                BirthDate = birthDate.Value.Date,
                Gender = gender,
                FacePhoto = photoBytes,
                FacePhotoType = photoType,
                FingerName = pending.Finger,
                FingerprintTemplate = pending.Template,
                FingerprintImage = pending.ImagePng,
                Status = "Pending",
                CapturedBy = userId,
                CapturedAt = DateTime.Now
            };

            try
            {
                using (var db = new BiometricsContext())
                {
                    db.EnsureTable();
                    db.BiometricCaptures.Add(capture);
                    db.SaveChanges();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Saving biometric capture failed: " + ex);
                form.Errors.Add("The capture could not be saved. Check the database connection and try submitting again.");
                return View(ViewPath, form);
            }

            Session.Remove(PendingKey);
            WriteAuditLog(userId, capture);

            TempData["SuccessMessage"] = "Biometrics saved as " + capture.CaptureCode + ". Proceed with authentication.";
            TempData["BiometricCaptureId"] = capture.CaptureId;
            return RedirectToAction("AuthOffender", "Enforcement", new
            {
                biometricCode = capture.CaptureCode,
                facePath = Url.Action("Photo", "ScanBiometrics", new { id = capture.CaptureId }),
                fingerPath = capture.FingerprintImage == null ? null :
                    Url.Action("Fingerprint", "ScanBiometrics", new { id = capture.CaptureId })
            });
        }

        // GET: ScanBiometrics/Photo/5  -> face photo of capture 5 (use in <img src="...">)
        [HttpGet]
        public ActionResult Photo(int id)
        {
            Response.Cache.SetNoStore();
            using (var db = new BiometricsContext())
            {
                db.EnsureTable();
                var item = db.BiometricCaptures.Where(c => c.CaptureId == id)
                    .Select(c => new { c.FacePhoto, c.FacePhotoType }).FirstOrDefault();
                if (item == null || item.FacePhoto == null) return HttpNotFound();
                return File(item.FacePhoto, item.FacePhotoType ?? "image/jpeg");
            }
        }

        // GET: ScanBiometrics/Fingerprint/5  -> fingerprint picture of capture 5
        [HttpGet]
        public ActionResult Fingerprint(int id)
        {
            Response.Cache.SetNoStore();
            using (var db = new BiometricsContext())
            {
                db.EnsureTable();
                byte[] image = db.BiometricCaptures.Where(c => c.CaptureId == id)
                    .Select(c => c.FingerprintImage).FirstOrDefault();
                if (image == null) return HttpNotFound();
                return File(image, "image/png");
            }
        }

        private Task<ZkFingerReply> ReadZkFingerAsync(string operation) =>
            ZkFingerBridge.ReadAsync(operation, Server.MapPath("~/App_Data/ZkFingerWorker.exe"), Request.IsLocal);

        private static PendingFingerprint ZkFingerCapture(string finger, ZkFingerReply reply, bool includeImage)
        {
            const string prefix = "data:image/png;base64,";
            if (string.IsNullOrEmpty(reply.template) || reply.image == null ||
                !reply.image.StartsWith(prefix, StringComparison.Ordinal))
                throw new FingerprintException("The reader returned an incomplete print. Scan again.");

            try
            {
                byte[] template = Convert.FromBase64String(reply.template);
                if (template.Length == 0 || template.Length > 2048)
                    throw new FingerprintException("The reader returned an invalid template size. Scan again.");
                return new PendingFingerprint
                {
                    Token = Guid.NewGuid().ToString("N"),
                    Finger = finger,
                    Template = template,
                    ImagePng = includeImage ? Convert.FromBase64String(reply.image.Substring(prefix.Length)) : null
                };
            }
            catch (FormatException) { throw new FingerprintException("The reader returned an invalid print. Scan again."); }
        }

        // ------------------------------------------------------------------

        /// <summary>
        /// Test mode for when the scanner isn't plugged in: open the page with ?simulate=1.
        /// Only works on this computer while running from Visual Studio (debug mode).
        /// </summary>
        private bool IsSimulation(string simulate)
        {
            return simulate == "1" && Request.IsLocal && HttpContext.IsDebuggingEnabled;
        }

        private static byte[] SimulatedFingerprintPng()
        {
            using (var bitmap = new Bitmap(256, 288))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var pen = new Pen(Color.FromArgb(70, 70, 70), 3))
            using (var font = new Font("Arial", 11, FontStyle.Bold))
            using (var stream = new MemoryStream())
            {
                graphics.Clear(Color.White);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < 16; i++)
                {
                    graphics.DrawEllipse(pen, 120 - i * 7, 140 - i * 8, 16 + i * 14, 20 + i * 16);
                }
                graphics.DrawString("TEST MODE", font, Brushes.Red, 85, 262);
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        private static void WriteAuditLog(int? userId, BiometricCapture capture)
        {
            if (userId == null) return;
            try
            {
                using (var db = new JuvenileContext())
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        UserId = userId.Value,
                        Action = "Captured Biometrics",
                        EntityType = "BiometricCapture",
                        EntityId = capture.CaptureCode,
                        Details = "Face photo and " + capture.FingerName + " captured for " + capture.FullName,
                        CreatedAt = DateTime.Now
                    });
                    db.SaveChanges();
                }
            }
            catch (Exception ex)
            {
                // The capture is already saved; a failed audit entry should not stop the officer.
                System.Diagnostics.Debug.WriteLine("Audit log failed: " + ex);
            }
        }

        private static string ToDataUrl(byte[] bytes, string mimeType)
        {
            return bytes == null ? null : "data:" + mimeType + ";base64," + Convert.ToBase64String(bytes);
        }

        private static readonly Regex DataUrlPattern =
            new Regex(@"^data:(image/(?:jpeg|png));base64,([A-Za-z0-9+/=]+)$", RegexOptions.Compiled);

        private static bool TryReadDataUrl(string dataUrl, out byte[] bytes, out string mimeType)
        {
            bytes = null;
            mimeType = null;
            if (string.IsNullOrEmpty(dataUrl)) return false;

            Match match = DataUrlPattern.Match(dataUrl.Trim());
            if (!match.Success) return false;

            try
            {
                bytes = Convert.FromBase64String(match.Groups[2].Value);
            }
            catch (FormatException)
            {
                return false;
            }
            mimeType = match.Groups[1].Value;
            if (mimeType == "image/jpeg")
                return bytes.Length >= 4 && bytes[0] == 0xff && bytes[1] == 0xd8 &&
                       bytes[bytes.Length - 2] == 0xff && bytes[bytes.Length - 1] == 0xd9;
            byte[] pngSignature = { 137, 80, 78, 71, 13, 10, 26, 10 };
            return bytes.Length >= pngSignature.Length && bytes.Take(pngSignature.Length).SequenceEqual(pngSignature);
        }
    }
}
