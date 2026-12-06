using Juvenile_Record_System.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;
using System.Web.Mvc;

namespace Juvenile_Record_System.Controllers
{
    [AuthorizeRole("Enforcement Officer", "Enforcement", "Officer", "Review Officer")]
    public class ManageProfileController : Controller
    {
        private const string ViewPath = "~/Views/Enforcement/ManageProfile.cshtml";

        // Demo profiles in server memory — never written to SQL Server
        private static readonly List<OffenderProfileRecord> DemoProfiles = new List<OffenderProfileRecord>
        {
            new OffenderProfileRecord
            {
                OffenderId = 101,
                BiometricCode = "BIO-2026-001",
                FullName = "Jamie Example",
                Birthday = new DateTime(2010, 4, 16),
                ResidentialAddress = "123 Example Lane, Sampleville, ZZ 00000",
                GuardianName = "Taylor Example",
                HasFaceScan = true,
                HasFingerprintScan = true
            }
        };

        // GET: /ManageProfile?biometricCode=BIO-2026-001  (Update Existing)
        // GET: /ManageProfile?mode=create                 (Create New)
        [HttpGet]
        public ActionResult Index(string biometricCode = null, string mode = null)
        {
            var model = new ManageProfileViewModel
            {
                IsDemo = true
            };

            // Determine whether opening an existing record (e.g., from AuthOffender) or creating a new one
            OffenderProfileRecord existing = null;
            if (!string.Equals(mode, "create", StringComparison.OrdinalIgnoreCase))
            {
                string targetCode = !string.IsNullOrWhiteSpace(biometricCode)
                    ? biometricCode.Trim()
                    : (string.Equals(mode, "update", StringComparison.OrdinalIgnoreCase) ? "BIO-2026-001" : null);

                if (!string.IsNullOrWhiteSpace(targetCode))
                {
                    existing = DemoProfiles.FirstOrDefault(p =>
                        string.Equals(p.BiometricCode, targetCode, StringComparison.OrdinalIgnoreCase));
                }
            }

            if (existing != null)
            {
                model.IsExistingRecord = true;
                model.OffenderId = existing.OffenderId;
                model.BiometricCode = existing.BiometricCode;
                model.FullName = existing.FullName;
                model.Birthday = existing.Birthday.ToString("yyyy-MM-dd");
                model.ResidentialAddress = existing.ResidentialAddress;
                model.GuardianName = existing.GuardianName;
                model.HasFaceScan = existing.HasFaceScan;
                model.HasFingerprintScan = existing.HasFingerprintScan;
                model.FaceScanPreviewUrl = existing.FaceScanPreviewUrl;
                model.FingerprintScanPreviewUrl = existing.FingerprintScanPreviewUrl;
            }
            else
            {
                model.IsExistingRecord = false;
                model.BiometricCode = "BIO-2026-" + (DemoProfiles.Count + 1).ToString("D3");
                model.HasFaceScan = false;
                model.HasFingerprintScan = false;
            }

            return View(ViewPath, model);
        }

        // POST: /ManageProfile
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(ManageProfileViewModel model, HttpPostedFileBase FaceScanFile, HttpPostedFileBase FingerprintScanFile)
        {
            model.IsDemo = true;

            if (FaceScanFile != null && FaceScanFile.ContentLength > 0)
            {
                model.HasFaceScan = true;
                model.FaceScanFileName = FaceScanFile.FileName;
            }

            if (FingerprintScanFile != null && FingerprintScanFile.ContentLength > 0)
            {
                model.HasFingerprintScan = true;
                model.FingerprintScanFileName = FingerprintScanFile.FileName;
            }

            // 1. Validate Mandatory Fields -> triggers "Error: Fields Missing"
            DateTime parsedBirthday = DateTime.MinValue;
            bool missingFields =
                string.IsNullOrWhiteSpace(model.FullName) ||
                string.IsNullOrWhiteSpace(model.Birthday) ||
                !DateTime.TryParse(model.Birthday, out parsedBirthday) ||
                string.IsNullOrWhiteSpace(model.ResidentialAddress) ||
                string.IsNullOrWhiteSpace(model.GuardianName);

            // For new registrations, both biometric scans are also required
            if (!model.IsExistingRecord && (!model.HasFaceScan || !model.HasFingerprintScan))
            {
                missingFields = true;
            }

            if (missingFields)
            {
                ViewBag.ErrorMessage = "Error: Fields Missing — All four juvenile details and required biometric scans must be completed before saving.";
                return View(ViewPath, model);
            }

            // 2. Validate Duplicate / Conflicting Profile -> triggers "Error: Records Exists"
            string normalizedName = model.FullName.Trim();
            bool duplicateExists = DemoProfiles.Any(p =>
                (!model.IsExistingRecord || p.OffenderId != model.OffenderId) &&
                string.Equals(p.FullName.Trim(), normalizedName, StringComparison.OrdinalIgnoreCase) &&
                p.Birthday.Date == parsedBirthday.Date);

            if (duplicateExists)
            {
                ViewBag.ErrorMessage = "Error: Records Exists — A juvenile profile with the same full name and birthday already resides in the database.";
                return View(ViewPath, model);
            }

            // 3. Save to In-Memory Demo Store
            if (model.IsExistingRecord)
            {
                var record = DemoProfiles.FirstOrDefault(p => p.OffenderId == model.OffenderId);
                if (record != null)
                {
                    record.FullName = normalizedName;
                    record.Birthday = parsedBirthday;
                    record.ResidentialAddress = model.ResidentialAddress.Trim();
                    record.GuardianName = model.GuardianName.Trim();
                    record.HasFaceScan = model.HasFaceScan;
                    record.HasFingerprintScan = model.HasFingerprintScan;
                }
                ViewBag.SuccessMessage = "Offender profile successfully updated in demo memory.";
            }
            else
            {
                int nextId = DemoProfiles.Any() ? DemoProfiles.Max(p => p.OffenderId) + 1 : 101;
                DemoProfiles.Add(new OffenderProfileRecord
                {
                    OffenderId = nextId,
                    BiometricCode = string.IsNullOrWhiteSpace(model.BiometricCode)
                        ? "BIO-2026-" + nextId.ToString("D3")
                        : model.BiometricCode,
                    FullName = normalizedName,
                    Birthday = parsedBirthday,
                    ResidentialAddress = model.ResidentialAddress.Trim(),
                    GuardianName = model.GuardianName.Trim(),
                    HasFaceScan = model.HasFaceScan,
                    HasFingerprintScan = model.HasFingerprintScan
                });

                model.OffenderId = nextId;
                model.IsExistingRecord = true;
                ViewBag.SuccessMessage = "New offender profile registered in demo memory (no database writes).";
            }

            return View(ViewPath, model);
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

    public class OffenderProfileRecord
    {
        public int OffenderId { get; set; }
        public string BiometricCode { get; set; }
        public string FullName { get; set; }
        public DateTime Birthday { get; set; }
        public string ResidentialAddress { get; set; }
        public string GuardianName { get; set; }
        public bool HasFaceScan { get; set; }
        public bool HasFingerprintScan { get; set; }
        public string FaceScanPreviewUrl { get; set; }
        public string FingerprintScanPreviewUrl { get; set; }
    }

    public class ManageProfileViewModel
    {
        public bool IsDemo { get; set; }
        public bool IsExistingRecord { get; set; }

        public int OffenderId { get; set; }
        public string BiometricCode { get; set; }

        public string FullName { get; set; }
        public string Birthday { get; set; }
        public string ResidentialAddress { get; set; }
        public string GuardianName { get; set; }

        public bool HasFaceScan { get; set; }
        public bool HasFingerprintScan { get; set; }
        public string FaceScanFileName { get; set; }
        public string FingerprintScanFileName { get; set; }
        public string FaceScanPreviewUrl { get; set; }
        public string FingerprintScanPreviewUrl { get; set; }
    }
}