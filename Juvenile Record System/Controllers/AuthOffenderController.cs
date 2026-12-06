using Juvenile_Record_System.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Mvc;

namespace Juvenile_Record_System.Controllers
{
    [AuthorizeRole("Enforcement Officer", "Enforcement", "Officer", "Review Officer")]
    public class AuthOffenderController : Controller
    {
        private const string ViewPath = "~/Views/Enforcement/AuthOffender.cshtml";

        // Demo biometric templates in server memory — never written to SQL Server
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
        public ActionResult Index(string demo = "match", string biometricCode = null, string facePath = null, string fingerPath = null)
        {
            var model = new AuthenticateOffenderViewModel
            {
                IsDemo = true,
                DemoScenario = demo,
                FaceScanPath = facePath,
                FingerprintScanPath = fingerPath,
                Status = "Ready"
            };

            if (string.Equals(demo, "missing", StringComparison.OrdinalIgnoreCase))
            {
                model.FaceCaptured = false;
                model.FingerprintCaptured = false;
                model.Status = "Incomplete";
            }
            else if (string.Equals(demo, "fail", StringComparison.OrdinalIgnoreCase))
            {
                model.FaceCaptured = true;
                model.FingerprintCaptured = true;
                model.IncomingBiometricCode = "UNKNOWN-SCAN-999";
            }
            else
            {
                model.FaceCaptured = true;
                model.FingerprintCaptured = true;
                model.IncomingBiometricCode = !string.IsNullOrWhiteSpace(biometricCode)
                    ? biometricCode
                    : "BIO-2026-001";
            }

            return View(ViewPath, model);
        }

        // POST: /AuthOffender
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(AuthenticateOffenderViewModel model)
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

            // Step 1: Extract Scanned Biometric Data
            model.Step1Status = "Completed";

            // Step 2: Query Database Templates (in-memory DemoTemplates when IsDemo == true)
            model.Step2Status = "Completed";

            // Step 3: Match Feature Vectors
            BiometricTemplateRecord matchedRecord = null;
            if (!string.IsNullOrWhiteSpace(model.IncomingBiometricCode))
            {
                matchedRecord = DemoTemplates.FirstOrDefault(t =>
                    string.Equals(t.BiometricCode, model.IncomingBiometricCode.Trim(), StringComparison.OrdinalIgnoreCase));
            }

            if (matchedRecord != null)
            {
                model.Status = "Authenticated";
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

        // GET: /AuthOffender/Recapture
        [HttpGet]
        public ActionResult Recapture()
        {
            return RedirectToAction("Index", new { demo = "match" });
        }

        // Keep layout header/sidebar profile variables populated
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
        public string FaceScanPath { get; set; }
        public string FingerprintScanPath { get; set; }

        public string Status { get; set; } = "Ready";
        public string Step1Status { get; set; } = "Pending";
        public string Step2Status { get; set; } = "Pending";
        public string Step3Status { get; set; } = "Pending";

        public int? MatchedOffenderId { get; set; }
        public string MatchedBiometricCode { get; set; }
        public string MatchedFullName { get; set; }
        public string MatchedBirthday { get; set; }
        public double MatchConfidence { get; set; }
    }
}