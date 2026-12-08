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

        private static readonly List<BiometricTemplateRecord> DemoTemplates = new List<BiometricTemplateRecord>
        {
            new BiometricTemplateRecord
            {
                OffenderId = 101,
                BiometricCode = "BIO-2026-001",
                FullName = "Jamie Example",
                Birthday = new DateTime(2010, 4, 16),
                ResidentialAddress = "123 Example Lane, Sampleville, ZZ 00000",
                GuardianName = "Taylor Example",
                FaceVectorHash = "FACE-VEC-98A1",
                FingerprintTemplateId = "FP-AS608-001",
                MatchConfidence = 98.4
            }
        };

        // GET: /AuthOffender
        [HttpGet]
        public ActionResult Index(string demo = null, string biometricCode = null, string facePath = null, string fingerPath = null)
        {
            bool useDemo = !string.IsNullOrWhiteSpace(demo) && string.IsNullOrWhiteSpace(biometricCode);

            var model = new AuthenticateOffenderViewModel
            {
                IsDemo = useDemo,
                DemoScenario = useDemo ? demo.Trim().ToLowerInvariant() : null,
                FaceScanPath = facePath,
                FingerprintScanPath = fingerPath,
                Status = "Ready"
            };

            if (useDemo)
            {
                if (model.DemoScenario == "missing")
                {
                    model.FaceCaptured = false;
                    model.FingerprintCaptured = false;
                    model.Status = "Incomplete";
                }
                else if (model.DemoScenario == "fail")
                {
                    model.FaceCaptured = true;
                    model.FingerprintCaptured = true;
                    model.IncomingBiometricCode = "UNKNOWN-SCAN-999";
                }
                else
                {
                    model.DemoScenario = "match";
                    model.FaceCaptured = true;
                    model.FingerprintCaptured = true;
                    model.IncomingBiometricCode = "BIO-2026-001";
                }

                return View(ViewPath, model);
            }

            // Real database mode: load pending captures from dbo.biometric_captures
            PopulateFromDatabase(model, biometricCode);
            return View(ViewPath, model);
        }

        // POST: /AuthOffender
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(AuthenticateOffenderViewModel model)
        {
            if (model.IsDemo)
            {
                return ProcessDemoAuthentication(model);
            }

            LoadPendingCapturesList(model);

            if (string.IsNullOrWhiteSpace(model.IncomingBiometricCode))
            {
                model.Status = "Incomplete";
                model.Step1Status = "Failed";
                model.Step2Status = "Pending";
                model.Step3Status = "Pending";
                ViewBag.ErrorMessage = "No biometric capture selected. Capture biometrics in Module 1 first.";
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
                        return View(ViewPath, model);
                    }

                    model.IncomingBiometricCode = capture.CaptureCode;
                    model.CapturedFullName = capture.FullName;
                    model.CapturedBirthday = capture.BirthDate.ToString("yyyy-MM-dd");
                    model.CapturedGender = capture.Gender;
                    model.CapturedFingerName = capture.FingerName;
                    model.FaceCaptured = capture.FacePhoto != null && capture.FacePhoto.Length > 0;
                    model.FingerprintCaptured = capture.FingerprintTemplate != null && capture.FingerprintTemplate.Length > 0;
                    model.FaceScanPath = model.FaceCaptured ? Url.Action("Photo", "ScanBiometrics", new { id = capture.CaptureId }) : null;
                    model.FingerprintScanPath = (capture.FingerprintImage != null && capture.FingerprintImage.Length > 0)
                        ? Url.Action("Fingerprint", "ScanBiometrics", new { id = capture.CaptureId })
                        : null;

                    // Step 1: Verify captured face & fingerprint templates exist
                    if (!model.FaceCaptured || !model.FingerprintCaptured)
                    {
                        model.Status = "Incomplete";
                        model.Step1Status = "Failed";
                        model.Step2Status = "Pending";
                        model.Step3Status = "Pending";
                        ViewBag.ErrorMessage = "Both face photo and fingerprint template are required before authentication.";
                        return View(ViewPath, model);
                    }
                    model.Step1Status = "Completed";

                    // Step 2: Query dbo.juveniles & prior captures for an existing offender match
                    Juvenile matchedJuvenile = null;

                    if (capture.JuvenileId.HasValue)
                    {
                        matchedJuvenile = juvDb.Juveniles.FirstOrDefault(j => j.JuvenileId == capture.JuvenileId.Value);
                    }

                    if (matchedJuvenile == null)
                    {
                        matchedJuvenile = juvDb.Juveniles.FirstOrDefault(j =>
                            j.BiometricTemplateId == capture.CaptureCode);
                    }

                    if (matchedJuvenile == null)
                    {
                        var priorCapture = bioDb.BiometricCaptures
                            .Where(c => c.CaptureId != capture.CaptureId && c.JuvenileId != null)
                            .ToList()
                            .FirstOrDefault(c => c.FingerprintTemplate != null &&
                                                 c.FingerprintTemplate.SequenceEqual(capture.FingerprintTemplate));

                        if (priorCapture != null && priorCapture.JuvenileId.HasValue)
                        {
                            matchedJuvenile = juvDb.Juveniles.FirstOrDefault(j => j.JuvenileId == priorCapture.JuvenileId.Value);
                        }
                    }

                    if (matchedJuvenile == null)
                    {
                        string normalizedName = (capture.FullName ?? "").Trim();
                        DateTime dob = capture.BirthDate.Date;
                        matchedJuvenile = juvDb.Juveniles.FirstOrDefault(j =>
                            j.FullName.Equals(normalizedName, StringComparison.OrdinalIgnoreCase) &&
                            j.BirthDate == dob);
                    }

                    model.Step2Status = "Completed";

                    // Step 3: Finalize authentication result & set Session handoff for Module 3 (CheckRecords)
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
                        // Valid checkpoint capture with no prior juvenile profile -> ready for CheckRecords ("New")
                        templateIdForSession = capture.CaptureCode;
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
                    LoadPendingCapturesList(model, bioDb, capture);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Authenticate offender error: " + ex);
                model.Status = "Failed";
                model.Step3Status = "Failed";
                var rootEx = ex.GetBaseException(); ViewBag.ErrorMessage = "Database error while authenticating biometrics: " + rootEx.Message;
            }

            return View(ViewPath, model);
        }

        // GET: /AuthOffender/Recapture
        [HttpGet]
        public ActionResult Recapture(bool isDemo = false)
        {
            Session.Remove("OffenderAuthenticated");
            Session.Remove("AuthenticatedTemplateId");
            Session.Remove("AuthenticatedCaptureId");

            if (isDemo)
            {
                return RedirectToAction("Index", new { demo = "match" });
            }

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
                    bool hasActiveSession = Session["OffenderAuthenticated"] is bool authFlag && authFlag && Session["AuthenticatedCaptureId"] != null;

                    if (!string.IsNullOrWhiteSpace(requestedCode) && BiometricCapture.TryParseCode(requestedCode, out parsedId))
                    {
                        capture = bioDb.BiometricCaptures.FirstOrDefault(c => c.CaptureId == parsedId);
                    }
                    else if (hasActiveSession)
                    {
                        int sessionCapId = Convert.ToInt32(Session["AuthenticatedCaptureId"]);
                        capture = bioDb.BiometricCaptures.FirstOrDefault(c => c.CaptureId == sessionCapId);
                    }
                    else
                    {
                        capture = bioDb.BiometricCaptures
                            .Where(c => c.Status == "Pending")
                            .OrderByDescending(c => c.CaptureId)
                            .FirstOrDefault();
                    }

                    LoadPendingCapturesList(model, bioDb, capture);

                    if (capture != null)
                    {
                        model.IncomingBiometricCode = capture.CaptureCode;
                        model.CapturedFullName = capture.FullName;
                        model.CapturedBirthday = capture.BirthDate.ToString("yyyy-MM-dd");
                        model.CapturedGender = capture.Gender;
                        model.CapturedFingerName = capture.FingerName;
                        model.FaceCaptured = capture.FacePhoto != null && capture.FacePhoto.Length > 0;
                        model.FingerprintCaptured = capture.FingerprintTemplate != null && capture.FingerprintTemplate.Length > 0;
                        model.FaceScanPath = model.FaceCaptured
                            ? Url.Action("Photo", "ScanBiometrics", new { id = capture.CaptureId })
                            : null;
                        model.FingerprintScanPath = (capture.FingerprintImage != null && capture.FingerprintImage.Length > 0)
                            ? Url.Action("Fingerprint", "ScanBiometrics", new { id = capture.CaptureId })
                            : null;
                        if (string.Equals(capture.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                        {
                            Session.Remove("OffenderAuthenticated");
                            Session.Remove("AuthenticatedTemplateId");
                            Session.Remove("AuthenticatedCaptureId");
                        }
                        model.Status = (model.FaceCaptured && model.FingerprintCaptured) ? "Ready" : "Incomplete";
                    }
                    else
                    {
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

        private void LoadPendingCapturesList(AuthenticateOffenderViewModel model, BiometricsContext existingContext = null, BiometricCapture pinnedCapture = null)
        {
            BiometricsContext db = existingContext ?? new BiometricsContext();
            try
            {
                db.EnsureTable();
                var rows = db.BiometricCaptures
                    .Where(c => c.Status == "Pending")
                    .OrderByDescending(c => c.CaptureId)
                    .Take(20)
                    .Select(c => new
                    {
                        c.CaptureId,
                        c.FullName,
                        c.Status
                    })
                    .ToList();

                var options = new List<PendingCaptureOption>();

                if (pinnedCapture != null && !rows.Any(r => r.CaptureId == pinnedCapture.CaptureId))
                {
                    options.Add(new PendingCaptureOption
                    {
                        CaptureCode = pinnedCapture.CaptureCode,
                        DisplayLabel = $"{pinnedCapture.CaptureCode} - {pinnedCapture.FullName} ({pinnedCapture.Status})"
                    });
                }

                options.AddRange(rows.Select(r => new PendingCaptureOption
                {
                    CaptureCode = BiometricCapture.FormatCode(r.CaptureId),
                    DisplayLabel = $"{BiometricCapture.FormatCode(r.CaptureId)} - {r.FullName} ({r.Status})"
                }));

                model.AvailableCaptures = options;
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

        private ActionResult ProcessDemoAuthentication(AuthenticateOffenderViewModel model)
        {
            if (!model.FaceCaptured || !model.FingerprintCaptured)
            {
                model.Status = "Incomplete";
                model.Step1Status = "Failed";
                model.Step2Status = "Pending";
                model.Step3Status = "Pending";
                ViewBag.ErrorMessage = "Both face scan and fingerprint scan are required before authentication.";
                return View(ViewPath, model);
            }

            model.Step1Status = "Completed";
            model.Step2Status = "Completed";

            var matchedRecord = !string.IsNullOrWhiteSpace(model.IncomingBiometricCode)
                ? DemoTemplates.FirstOrDefault(t =>
                    string.Equals(t.BiometricCode, model.IncomingBiometricCode.Trim(), StringComparison.OrdinalIgnoreCase))
                : null;

            if (matchedRecord != null)
            {
                model.Status = "Authenticated";
                model.IsExistingOffenderMatch = true;
                model.Step3Status = "Completed";
                model.MatchedOffenderId = matchedRecord.OffenderId;
                model.MatchedBiometricCode = matchedRecord.BiometricCode;
                model.MatchedFullName = matchedRecord.FullName;
                model.MatchedBirthday = matchedRecord.Birthday.ToString("MM/dd/yyyy");
                model.MatchConfidence = matchedRecord.MatchConfidence;
            }
            else
            {
                model.Status = "Failed";
                model.Step3Status = "Failed";
            }

            return View(ViewPath, model);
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

    public class BiometricTemplateRecord
    {
        public int OffenderId { get; set; }
        public string BiometricCode { get; set; }
        public string FullName { get; set; }
        public DateTime Birthday { get; set; }
        public string ResidentialAddress { get; set; }
        public string GuardianName { get; set; }
        public string FaceVectorHash { get; set; }
        public string FingerprintTemplateId { get; set; }
        public double MatchConfidence { get; set; }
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





