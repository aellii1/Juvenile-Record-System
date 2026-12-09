using Juvenile_Record_System.Helpers;
using Juvenile_Record_System.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Mvc;

namespace Juvenile_Record_System.Controllers
{
    [AuthorizeRole("Enforcement Officer", "Enforcement", "Officer", "Review Officer", "Admin", "Administrator")]
    public class AuthOffenderController : Controller
    {
        private const string ViewPath = "~/Views/Enforcement/AuthOffender.cshtml";

        // GET: /AuthOffender
        [HttpGet]
        public ActionResult Index(string biometricCode = null, string facePath = null, string fingerPath = null)
        {
            var model = new AuthenticateOffenderViewModel
            {
                IsDemo = false,
                DemoScenario = null,
                FaceScanPath = facePath,
                FingerprintScanPath = fingerPath,
                Status = "Ready"
            };

            PopulateFromDatabase(model, biometricCode);
            return View(ViewPath, model);
        }

        // POST: /AuthOffender
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(AuthenticateOffenderViewModel model)
        {
            model = model ?? new AuthenticateOffenderViewModel();
            model.IsDemo = false;
            model.DemoScenario = null;

            LoadCapturesList(model);

            if (string.IsNullOrWhiteSpace(model.IncomingBiometricCode))
            {
                model.Status = "Incomplete";
                model.Step1Status = "Failed";
                model.Step2Status = "Pending";
                model.Step3Status = "Pending";
                ViewBag.ErrorMessage = "No biometric capture selected. Capture biometrics in Scan Biometrics first.";
                return View(ViewPath, model);
            }

            int captureId;
            if (!BiometricCapture.TryParseCode(model.IncomingBiometricCode, out captureId))
            {
                model.Status = "Failed";
                model.Step1Status = "Failed";
                model.Step2Status = "Pending";
                model.Step3Status = "Failed";
                ViewBag.ErrorMessage = "Invalid biometric capture code format.";
                return View(ViewPath, model);
            }

            try
            {
                using (var bioDb = new BiometricsContext())
                using (var juvDb = new JuvenileContext())
                {
                    bioDb.EnsureTable();
                    var capture = bioDb.BiometricCaptures.FirstOrDefault(c => c.CaptureId == captureId);

                    if (capture == null)
                    {
                        model.Status = "Failed";
                        model.Step1Status = "Failed";
                        model.Step2Status = "Pending";
                        model.Step3Status = "Failed";
                        ViewBag.ErrorMessage = "Biometric capture " + model.IncomingBiometricCode + " was not found in the database.";
                        LoadCapturesList(model, bioDb);
                        return View(ViewPath, model);
                    }

                    BindCaptureToModel(model, capture);

                    // Step 1: Verify captured face & fingerprint templates exist
                    if (!model.FaceCaptured || !model.FingerprintCaptured)
                    {
                        model.Status = "Incomplete";
                        model.Step1Status = "Failed";
                        model.Step2Status = "Pending";
                        model.Step3Status = "Pending";
                        ViewBag.ErrorMessage = "Both face photo and fingerprint template are required before authentication.";
                        LoadCapturesList(model, bioDb);
                        return View(ViewPath, model);
                    }
                    model.Step1Status = "Completed";

                    // Step 2: Match only against active records currently in dbo.Juveniles
                    Juvenile matchedJuvenile = juvDb.Juveniles.FirstOrDefault(j =>
                        j.RecordStatus == "Active" &&
                        (j.BiometricTemplateId == capture.CaptureCode ||
                         (capture.JuvenileId.HasValue && j.JuvenileId == capture.JuvenileId.Value)));

                    if (matchedJuvenile == null && !string.IsNullOrWhiteSpace(capture.FullName))
                    {
                        string normalizedName = capture.FullName.Trim().ToLower();
                        DateTime dob = capture.BirthDate.Date;
                        matchedJuvenile = juvDb.Juveniles.FirstOrDefault(j =>
                            j.RecordStatus == "Active" &&
                            j.FullName != null &&
                            j.FullName.Trim().ToLower() == normalizedName &&
                            j.BirthDate == dob);
                    }

                    model.Step2Status = "Completed";

                    // Step 3: Finalize authentication result & mark capture as handed off to CheckRecords
                    string templateIdForSession;

                    if (matchedJuvenile != null)
                    {
                        if (string.IsNullOrWhiteSpace(matchedJuvenile.BiometricTemplateId))
                        {
                            matchedJuvenile.BiometricTemplateId = capture.CaptureCode;
                            matchedJuvenile.UpdatedAt = DateTime.Now;
                        }

                        templateIdForSession = matchedJuvenile.BiometricTemplateId;
                        capture.JuvenileId = matchedJuvenile.JuvenileId;
                        capture.Status = "Matched";

                        model.IsExistingOffenderMatch = true;
                        model.MatchedOffenderId = matchedJuvenile.JuvenileId;
                        model.MatchedBiometricCode = templateIdForSession;
                        model.MatchedFullName = matchedJuvenile.FullName;
                        model.MatchedBirthday = matchedJuvenile.BirthDate.ToString("MM/dd/yyyy");
                        model.MatchConfidence = 98.5;
                    }
                    else
                    {
                        templateIdForSession = capture.CaptureCode;
                        capture.JuvenileId = null;
                        capture.Status = "Verified";

                        model.IsExistingOffenderMatch = false;
                        model.MatchedOffenderId = null;
                        model.MatchedBiometricCode = capture.CaptureCode;
                        model.MatchedFullName = capture.FullName;
                        model.MatchedBirthday = capture.BirthDate.ToString("MM/dd/yyyy");
                        model.MatchConfidence = 100.0;
                    }

                    bioDb.SaveChanges();
                    juvDb.SaveChanges();

                    Session["OffenderAuthenticated"] = true;
                    Session["AuthenticatedTemplateId"] = templateIdForSession;
                    Session["AuthenticatedCaptureId"] = capture.CaptureId;

                    WriteAuditLog(juvDb, capture, matchedJuvenile);

                    model.Status = "Authenticated";
                    model.Step3Status = "Completed";

                    // Refresh dropdown with remaining Pending/Captured items only
                    LoadCapturesList(model, bioDb);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Authenticate offender error: " + ex);
                model.Status = "Failed";
                model.Step3Status = "Failed";
                var rootEx = ex.GetBaseException();
                ViewBag.ErrorMessage = "Database error while authenticating biometrics: " + rootEx.Message;
            }

            return View(ViewPath, model);
        }

        // GET: /AuthOffender/Recapture
        [HttpGet]
        public ActionResult Recapture()
        {
            Session.Remove("OffenderAuthenticated");
            Session.Remove("AuthenticatedTemplateId");
            Session.Remove("AuthenticatedCaptureId");

            return RedirectToAction("Index", "ScanBiometrics");
        }

        private void PopulateFromDatabase(AuthenticateOffenderViewModel model, string requestedCode)
        {
            try
            {
                using (var bioDb = new BiometricsContext())
                {
                    bioDb.EnsureTable();

                    BiometricCapture capture = null;
                    int parsedId;

                    if (!string.IsNullOrWhiteSpace(requestedCode) && BiometricCapture.TryParseCode(requestedCode, out parsedId))
                    {
                        capture = bioDb.BiometricCaptures.FirstOrDefault(c =>
                            c.CaptureId == parsedId &&
                            (c.Status == "Pending" || c.Status == "Captured"));
                    }

                    if (capture == null)
                    {
                        capture = bioDb.BiometricCaptures
                            .Where(c => c.Status == "Pending" || c.Status == "Captured")
                            .OrderByDescending(c => c.CaptureId)
                            .FirstOrDefault();
                    }

                    LoadCapturesList(model, bioDb);

                    if (capture != null)
                    {
                        BindCaptureToModel(model, capture);
                        model.Status = (model.FaceCaptured && model.FingerprintCaptured) ? "Ready" : "Incomplete";
                    }
                    else
                    {
                        model.IncomingBiometricCode = null;
                        model.CapturedFullName = null;
                        model.CapturedBirthday = null;
                        model.CapturedGender = null;
                        model.CapturedFingerName = null;
                        model.FaceScanPath = null;
                        model.FingerprintScanPath = null;
                        model.FaceCaptured = false;
                        model.FingerprintCaptured = false;
                        model.Status = "Incomplete";
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Loading biometric captures failed: " + ex);
                model.FaceCaptured = false;
                model.FingerprintCaptured = false;
                model.Status = "Incomplete";
                ViewBag.ErrorMessage = "Unable to load biometric captures from the database.";
            }
        }

        private void BindCaptureToModel(AuthenticateOffenderViewModel model, BiometricCapture capture)
        {
            model.IncomingBiometricCode = capture.CaptureCode;
            model.CapturedFullName = capture.FullName;
            model.CapturedBirthday = capture.BirthDate.ToString("yyyy-MM-dd");
            model.CapturedGender = capture.Gender;
            model.CapturedFingerName = capture.FingerName;

            model.FaceCaptured = capture.FacePhoto != null && capture.FacePhoto.Length > 0;
            model.FingerprintCaptured = capture.FingerprintTemplate != null && capture.FingerprintTemplate.Length > 0;

            if (model.FaceCaptured)
            {
                string faceMime = string.IsNullOrWhiteSpace(capture.FacePhotoType) ? "image/png" : capture.FacePhotoType;
                model.FaceScanPath = "data:" + faceMime + ";base64," + Convert.ToBase64String(capture.FacePhoto);
            }
            else
            {
                model.FaceScanPath = null;
            }

            byte[] fingerBytes = (capture.FingerprintImage != null && capture.FingerprintImage.Length > 0)
                ? capture.FingerprintImage
                : capture.FingerprintTemplate;

            if (fingerBytes != null && fingerBytes.Length > 0)
            {
                model.FingerprintScanPath = "data:image/png;base64," + Convert.ToBase64String(fingerBytes);
            }
            else
            {
                model.FingerprintScanPath = null;
            }
        }

        private void LoadCapturesList(AuthenticateOffenderViewModel model, BiometricsContext existingContext = null)
        {
            BiometricsContext db = existingContext ?? new BiometricsContext();
            try
            {
                db.EnsureTable();

                var rows = db.BiometricCaptures
                    .Where(c => c.Status == "Pending" || c.Status == "Captured")
                    .OrderByDescending(c => c.CaptureId)
                    .Take(20)
                    .Select(c => new
                    {
                        c.CaptureId,
                        c.FullName,
                        c.Status
                    })
                    .ToList();

                model.AvailableCaptures = rows.Select(r => new PendingCaptureOption
                {
                    CaptureCode = BiometricCapture.FormatCode(r.CaptureId),
                    DisplayLabel = $"{BiometricCapture.FormatCode(r.CaptureId)} - {r.FullName} ({r.Status})"
                }).ToList();
            }
            catch
            {
                model.AvailableCaptures = new List<PendingCaptureOption>();
            }
            finally
            {
                if (existingContext == null) db.Dispose();
            }
        }

        private void WriteAuditLog(JuvenileContext db, BiometricCapture capture, Juvenile matchedJuvenile)
        {
            if (Session["UserId"] == null) return;
            try
            {
                int userId = Convert.ToInt32(Session["UserId"]);
                db.AuditLogs.Add(new AuditLog
                {
                    UserId = userId,
                    Action = "Authenticate offender",
                    EntityType = "BiometricCapture",
                    EntityId = capture.CaptureCode,
                    Details = matchedJuvenile != null
                        ? $"Biometric capture {capture.CaptureCode} matched existing offender J-{matchedJuvenile.JuvenileId:D5} ({matchedJuvenile.FullName})."
                        : $"Biometric capture {capture.CaptureCode} ({capture.FullName}) verified with no prior offender profile.",
                    CreatedAt = DateTime.Now
                });
                db.SaveChanges();
            }
            catch
            {
                // Non-blocking audit log
            }
        }

        protected override void OnActionExecuting(ActionExecutingContext filterContext)
        {
            base.OnActionExecuting(filterContext);

            if (Session["UserId"] != null)
            {
                int rawUserId = Convert.ToInt32(Session["UserId"]);
                ViewBag.FormattedUserId = $"U-{rawUserId:D3}";

                string fullName = Session["FullName"]?.ToString() ?? Session["Username"]?.ToString() ?? "Enforcement Officer";
                ViewBag.OfficerFullName = fullName;
                ViewBag.OfficerUsername = Session["Username"]?.ToString() ?? "Officer";
                ViewBag.OfficerRole = Session["RoleName"]?.ToString() ?? "Enforcement Officer";
                ViewBag.OfficerInitial = !string.IsNullOrEmpty(fullName) ? fullName.Trim().Substring(0, 1).ToUpper() : "E";
            }
        }
    }

    public class PendingCaptureOption
    {
        public string CaptureCode { get; set; }
        public string DisplayLabel { get; set; }
    }

    public class AuthenticateOffenderViewModel
    {
        public bool IsDemo { get; set; }
        public string DemoScenario { get; set; }

        public bool FaceCaptured { get; set; }
        public bool FingerprintCaptured { get; set; }
        public string IncomingBiometricCode { get; set; }
        public string CapturedFullName { get; set; }
        public string CapturedBirthday { get; set; }
        public string CapturedGender { get; set; }
        public string CapturedFingerName { get; set; }
        public string FaceScanPath { get; set; }
        public string FingerprintScanPath { get; set; }

        public List<PendingCaptureOption> AvailableCaptures { get; set; } = new List<PendingCaptureOption>();

        public string Status { get; set; } = "Ready";
        public string Step1Status { get; set; } = "Pending";
        public string Step2Status { get; set; } = "Pending";
        public string Step3Status { get; set; } = "Pending";

        public bool IsExistingOffenderMatch { get; set; }
        public int? MatchedOffenderId { get; set; }
        public string MatchedBiometricCode { get; set; }
        public string MatchedFullName { get; set; }
        public string MatchedBirthday { get; set; }
        public double MatchConfidence { get; set; }
    }
}