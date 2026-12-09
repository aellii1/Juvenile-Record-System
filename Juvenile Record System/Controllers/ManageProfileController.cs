using Juvenile_Record_System.Helpers;
using Juvenile_Record_System.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Mvc;

namespace Juvenile_Record_System.Controllers
{
    [AuthorizeRole("Enforcement Officer", "Enforcement", "Officer", "Review Officer")]
    public class ManageProfileController : Controller
    {
        private const string ViewPath = "~/Views/Enforcement/ManageProfile.cshtml";
        private readonly JuvenileContext db = new JuvenileContext();

        private static readonly string DemoFaceSvgDataUri =
            "data:image/svg+xml;utf8," + Uri.EscapeDataString(
                "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 200 200'>" +
                "<rect width='200' height='200' rx='18' fill='#eef2f7'/>" +
                "<circle cx='100' cy='76' r='34' fill='#d6a582'/>" +
                "<path d='M66 72c0-24 15-38 34-38s34 14 34 38c-8-10-20-14-34-14s-26 4-34 14z' fill='#2d3748'/>" +
                "<path d='M42 182c6-34 28-52 58-52s52 18 58 52' fill='#3b82f6'/>" +
                "<text x='100' y='192' text-anchor='middle' font-family='Arial,sans-serif' font-size='11' font-weight='bold' fill='#64748b'>FICTIONAL PORTRAIT</text>" +
                "</svg>");

        private static readonly string DemoFingerSvgDataUri =
            "data:image/svg+xml;utf8," + Uri.EscapeDataString(
                "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 200 200'>" +
                "<rect width='200' height='200' rx='18' fill='#f1f5f9'/>" +
                "<g fill='none' stroke='#475569' stroke-width='3' stroke-linecap='round'>" +
                "<path d='M100 38c-30 0-52 22-52 54 0 28 12 52 24 68'/>" +
                "<path d='M100 38c30 0 52 22 52 54 0 28-12 52-24 68'/>" +
                "<path d='M100 52c-22 0-38 16-38 40 0 24 10 44 20 58'/>" +
                "<path d='M100 52c22 0 38 16 38 40 0 24-10 44-20 58'/>" +
                "<path d='M100 66c-14 0-24 11-24 26 0 20 8 36 16 48'/>" +
                "<path d='M100 66c14 0 24 11 24 26 0 20-8 36-16 48'/>" +
                "<path d='M100 80c-6 0-10 5-10 12 0 15 6 28 10 38'/>" +
                "<path d='M100 80c6 0 10 5 10 12 0 15-6 28-10 38'/>" +
                "</g>" +
                "<text x='100' y='192' text-anchor='middle' font-family='Arial,sans-serif' font-size='11' font-weight='bold' fill='#64748b'>SIMULATED PRINT</text>" +
                "</svg>");

        // GET: /ManageProfile
        [HttpGet]
        public ActionResult Index(string tab = "new", int? queueId = null, string biometricCode = null, string mode = null, int? juvenileId = null, bool openModal = false, bool readOnly = false)
        {
            string normalizedTab = string.Equals(tab, "existing", StringComparison.OrdinalIgnoreCase) ? "existing" : "new";

            var model = new ManageProfileViewModel
            {
                ActiveTab = normalizedTab,
                OpenModal = openModal,
                IsReadOnly = readOnly
            };

            try
            {
                LoadQueueLists(model);

                PendingProfileQueueItem queueItem = null;
                if (queueId.HasValue && queueId.Value > 0)
                {
                    queueItem = PendingProfileQueueStore.GetById(queueId.Value);
                    if (queueItem != null)
                    {
                        model.QueueId = queueItem.QueueId;
                        biometricCode = queueItem.BiometricCode;
                        mode = queueItem.Mode;
                        juvenileId = queueItem.JuvenileId;
                        model.ActiveTab = string.Equals(queueItem.Mode, "update", StringComparison.OrdinalIgnoreCase) ? "existing" : "new";
                        model.OpenModal = true;
                    }
                }

                string code = biometricCode?.Trim();
                BiometricCapture capture = null;

                bool isUpdateMode = string.Equals(mode, "update", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(mode, "view", StringComparison.OrdinalIgnoreCase) ||
                                    (juvenileId.HasValue && juvenileId.Value > 0) ||
                                    normalizedTab == "existing";

                Juvenile juvenile = null;
                if (isUpdateMode)
                {
                    if (juvenileId.HasValue && juvenileId.Value > 0)
                    {
                        juvenile = db.Juveniles.FirstOrDefault(j => j.JuvenileId == juvenileId.Value);
                    }
                    else if (!string.IsNullOrWhiteSpace(code))
                    {
                        juvenile = db.Juveniles.FirstOrDefault(j => j.BiometricTemplateId == code);
                    }
                }

                if (juvenile != null && (openModal || isUpdateMode))
                {
                    model.IsExistingRecord = true;
                    model.OffenderId = juvenile.JuvenileId;
                    model.BiometricCode = !string.IsNullOrWhiteSpace(code) ? code : juvenile.BiometricTemplateId;
                    model.FullName = juvenile.FullName;
                    model.Birthday = juvenile.BirthDate != DateTime.MinValue ? juvenile.BirthDate.ToString("yyyy-MM-dd") : string.Empty;
                    model.ResidentialAddress = juvenile.Address;
                    model.GuardianName = ExtractGuardianFromAudit(juvenile.JuvenileId);
                }
                else if (openModal)
                {
                    model.IsExistingRecord = false;
                    model.BiometricCode = code;
                }

                if (openModal)
                {
                    capture = FindCapture(code, juvenile?.BiometricTemplateId);
                    if (capture != null)
                    {
                        if (string.IsNullOrWhiteSpace(model.FullName))
                        {
                            model.FullName = capture.FullName;
                        }
                        if (string.IsNullOrWhiteSpace(model.Birthday) && capture.BirthDate != DateTime.MinValue)
                        {
                            model.Birthday = capture.BirthDate.ToString("yyyy-MM-dd");
                        }
                        PopulateCapturePreviews(model, capture);
                    }
                    else if (queueItem != null && string.IsNullOrWhiteSpace(model.FullName))
                    {
                        model.FullName = queueItem.FullName;
                        model.Birthday = queueItem.BirthDate.HasValue && queueItem.BirthDate.Value != DateTime.MinValue
                            ? queueItem.BirthDate.Value.ToString("yyyy-MM-dd")
                            : string.Empty;
                    }
                }

                return View(ViewPath, model);
            }
            catch (Exception)
            {
                ViewBag.ErrorMessage = "Unable to load offender profile queue from the database.";
                return View(ViewPath, model);
            }
        }

        // POST: /ManageProfile
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Index(ManageProfileViewModel model, HttpPostedFileBase FaceScanFile, HttpPostedFileBase FingerprintScanFile)
        {
            model.ActiveTab = string.Equals(model.ActiveTab, "existing", StringComparison.OrdinalIgnoreCase) ? "existing" : "new";
            LoadQueueLists(model);

            if (model.IsReadOnly)
            {
                model.OpenModal = false;
                return View(ViewPath, model);
            }

            byte[] faceBytes = ReadUploadedBytes(FaceScanFile);
            byte[] fingerBytes = ReadUploadedBytes(FingerprintScanFile);

            if (faceBytes != null && faceBytes.Length > 0)
            {
                model.HasFaceScan = true;
                model.FaceScanFileName = FaceScanFile.FileName;
                model.FaceScanPreviewUrl = ToDataUri(faceBytes, FaceScanFile.ContentType, isFace: true);
            }

            if (fingerBytes != null && fingerBytes.Length > 0)
            {
                model.HasFingerprintScan = true;
                model.FingerprintScanFileName = FingerprintScanFile.FileName;
                model.FingerprintScanPreviewUrl = ToDataUri(fingerBytes, FingerprintScanFile.ContentType, isFace: false);
            }

            string bioCode = model.BiometricCode?.Trim();

            if (!string.IsNullOrWhiteSpace(bioCode) &&
                (string.IsNullOrWhiteSpace(model.FaceScanPreviewUrl) || string.IsNullOrWhiteSpace(model.FingerprintScanPreviewUrl)))
            {
                try
                {
                    var existingCapture = FindCapture(bioCode, null);
                    if (existingCapture != null)
                    {
                        if (string.IsNullOrWhiteSpace(model.FaceScanPreviewUrl))
                        {
                            model.FaceScanPreviewUrl = ToDataUri(existingCapture.FacePhoto, existingCapture.FacePhotoType, isFace: true);
                        }
                        if (string.IsNullOrWhiteSpace(model.FingerprintScanPreviewUrl))
                        {
                            byte[] storedFinger = existingCapture.FingerprintImage ?? existingCapture.FingerprintTemplate;
                            model.FingerprintScanPreviewUrl = ToDataUri(storedFinger, "image/png", isFace: false);
                        }
                    }
                }
                catch
                {
                }
            }

            DateTime parsedBirthday = DateTime.MinValue;
            bool missingFields =
                string.IsNullOrWhiteSpace(model.FullName) ||
                string.IsNullOrWhiteSpace(model.Birthday) ||
                !DateTime.TryParse(model.Birthday, out parsedBirthday) ||
                string.IsNullOrWhiteSpace(model.ResidentialAddress) ||
                string.IsNullOrWhiteSpace(model.GuardianName);

            if (!model.IsExistingRecord && (!model.HasFaceScan || !model.HasFingerprintScan))
            {
                missingFields = true;
            }

            if (missingFields)
            {
                model.OpenModal = true;
                ViewBag.ErrorMessage = "Error: Fields Missing — All four juvenile details and required biometric scans must be completed before saving.";
                return View(ViewPath, model);
            }

            string normalizedName = model.FullName.Trim();
            string normalizedAddress = model.ResidentialAddress.Trim();
            string normalizedGuardian = model.GuardianName.Trim();
            DateTime dobOnly = parsedBirthday.Date;

            try
            {
                string lowerName = normalizedName.ToLower();
                bool duplicateExists = db.Juveniles.Any(j =>
                    (!model.IsExistingRecord || j.JuvenileId != model.OffenderId) &&
                    j.FullName != null &&
                    j.FullName.Trim().ToLower() == lowerName &&
                    j.BirthDate == dobOnly);

                if (duplicateExists)
                {
                    model.OpenModal = true;
                    ViewBag.ErrorMessage = "Error: Records Exists — A juvenile profile with the same full name and birthday already resides in the database.";
                    return View(ViewPath, model);
                }

                int parsedCaptureId = 0;
                if (!string.IsNullOrWhiteSpace(bioCode) &&
                    ((faceBytes != null && faceBytes.Length > 0) || (fingerBytes != null && fingerBytes.Length > 0)) &&
                    BiometricCapture.TryParseCode(bioCode, out parsedCaptureId))
                {
                    using (var bioDb = new BiometricsContext())
                    {
                        bioDb.EnsureTable();
                        var capture = bioDb.BiometricCaptures.FirstOrDefault(c => c.CaptureId == parsedCaptureId);
                        if (capture != null)
                        {
                            if (faceBytes != null && faceBytes.Length > 0)
                            {
                                capture.FacePhoto = faceBytes;
                                capture.FacePhotoType = FaceScanFile.ContentType ?? "image/jpeg";
                            }
                            if (fingerBytes != null && fingerBytes.Length > 0)
                            {
                                capture.FingerprintTemplate = fingerBytes;
                                capture.FingerprintImage = fingerBytes;
                            }
                            bioDb.SaveChanges();
                        }
                    }
                }

                int userId = Session["UserId"] != null ? Convert.ToInt32(Session["UserId"]) : 0;

                if (model.IsExistingRecord)
                {
                    var juvenile = db.Juveniles.FirstOrDefault(j => j.JuvenileId == model.OffenderId);
                    if (juvenile == null)
                    {
                        model.OpenModal = true;
                        ViewBag.ErrorMessage = "The selected juvenile record could not be found in the database.";
                        return View(ViewPath, model);
                    }

                    juvenile.FullName = normalizedName;
                    juvenile.BirthDate = dobOnly;
                    juvenile.Address = normalizedAddress;
                    if (!string.IsNullOrWhiteSpace(bioCode))
                    {
                        juvenile.BiometricTemplateId = bioCode;
                    }
                    juvenile.UpdatedBy = userId > 0 ? (int?)userId : null;
                    juvenile.UpdatedAt = DateTime.Now;

                    if (userId > 0)
                    {
                        db.AuditLogs.Add(new AuditLog
                        {
                            UserId = userId,
                            Action = "Update existing offender profile",
                            EntityType = "Juvenile",
                            EntityId = juvenile.JuvenileId.ToString(),
                            Details = string.Format("Updated profile J-{0:D5} for {1} (Guardian: {2}, Template: {3}).",
                                juvenile.JuvenileId, normalizedName, normalizedGuardian, bioCode ?? juvenile.BiometricTemplateId),
                            CreatedAt = DateTime.Now
                        });
                    }

                    db.SaveChanges();
                    PendingProfileQueueStore.MarkCompleted(model.QueueId, bioCode);
                    TempData["SuccessMessage"] = string.Format("Juvenile profile J-{0:D5} updated and saved to the database.", juvenile.JuvenileId);
                    return RedirectToAction("Index", new { tab = "existing" });
                }
                else
                {
                    var newJuvenile = new Juvenile
                    {
                        FullName = normalizedName,
                        BirthDate = dobOnly,
                        Address = normalizedAddress,
                        BiometricTemplateId = bioCode,
                        RecordStatus = "Active",
                        CreatedBy = userId > 0 ? userId : 0,
                        CreatedAt = DateTime.Now
                    };

                    db.Juveniles.Add(newJuvenile);
                    db.SaveChanges();

                    if (userId > 0)
                    {
                        db.AuditLogs.Add(new AuditLog
                        {
                            UserId = userId,
                            Action = "Create new offender record",
                            EntityType = "Juvenile",
                            EntityId = newJuvenile.JuvenileId.ToString(),
                            Details = string.Format("Created new juvenile profile J-{0:D5} for {1} (Guardian: {2}, Template: {3}).",
                                newJuvenile.JuvenileId, normalizedName, normalizedGuardian, bioCode ?? "N/A"),
                            CreatedAt = DateTime.Now
                        });
                        db.SaveChanges();
                    }

                    PendingProfileQueueStore.MarkCompleted(model.QueueId, bioCode);
                    TempData["SuccessMessage"] = string.Format("New juvenile profile J-{0:D5} registered and now appears under Existing Offender.", newJuvenile.JuvenileId);
                    return RedirectToAction("Index", new { tab = "existing" });
                }
            }
            catch (Exception ex)
            {
                model.OpenModal = true;
                ViewBag.ErrorMessage = "Unable to save juvenile profile to the database: " + ex.Message;
                return View(ViewPath, model);
            }
        }

        // POST: /ManageProfile/DeleteJuvenile
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult DeleteJuvenile(int juvenileId)
        {
            try
            {
                var juvenile = db.Juveniles.FirstOrDefault(j => j.JuvenileId == juvenileId);
                if (juvenile == null)
                {
                    return RedirectToAction("Index", new { tab = "existing" });
                }

                string code = juvenile.BiometricTemplateId;
                string name = juvenile.FullName;

                db.Juveniles.Remove(juvenile);

                int userId = Session["UserId"] != null ? Convert.ToInt32(Session["UserId"]) : 0;
                if (userId > 0)
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        UserId = userId,
                        Action = "Delete existing offender profile",
                        EntityType = "Juvenile",
                        EntityId = juvenileId.ToString(),
                        Details = string.Format("Deleted juvenile profile J-{0:D5} ({1}, Template: {2}).",
                            juvenileId, name, code ?? "N/A"),
                        CreatedAt = DateTime.Now
                    });
                }

                db.SaveChanges();
                PendingProfileQueueStore.MarkCompleted(null, code);

                TempData["SuccessMessage"] = string.Format("Juvenile profile J-{0:D5} has been deleted.", juvenileId);
                return RedirectToAction("Index", new { tab = "existing" });
            }
            catch (Exception)
            {
                TempData["ErrorMessage"] = string.Format("Unable to delete this juvenile profile because it may be referenced by existing records.", juvenileId);
                return RedirectToAction("Index", new { tab = "existing" });
            }
        }

        private void LoadQueueLists(ManageProfileViewModel model)
        {
            var pending = PendingProfileQueueStore.GetPendingItems();

            model.NewOffenders = pending
                .Where(p => !string.Equals(p.Mode, "update", StringComparison.OrdinalIgnoreCase))
                .Select(p => new OffenderQueueRow
                {
                    QueueId = p.QueueId,
                    BiometricCode = p.BiometricCode,
                    FullName = string.IsNullOrWhiteSpace(p.FullName) ? "Unassigned Capture" : p.FullName,
                    BirthDateText = p.BirthDate.HasValue ? p.BirthDate.Value.ToString("yyyy-MM-dd") : "—",
                    Address = "Pending registration",
                    RecordStatus = "New (Pending)",
                    QueuedAtText = p.QueuedAt.ToString("MMM dd, hh:mm tt")
                }).ToList();

            var juveniles = db.Juveniles
                .OrderByDescending(j => j.JuvenileId)
                .ToList();

            model.ExistingOffenders = juveniles.Select(j => new OffenderQueueRow
            {
                QueueId = j.JuvenileId,
                JuvenileId = j.JuvenileId,
                BiometricCode = string.IsNullOrWhiteSpace(j.BiometricTemplateId) ? "—" : j.BiometricTemplateId,
                FullName = j.FullName,
                BirthDateText = j.BirthDate != DateTime.MinValue ? j.BirthDate.ToString("yyyy-MM-dd") : "—",
                Address = string.IsNullOrWhiteSpace(j.Address) ? "—" : j.Address,
                RecordStatus = string.IsNullOrWhiteSpace(j.RecordStatus) ? "Active" : j.RecordStatus,
                QueuedAtText = (j.UpdatedAt ?? j.CreatedAt).ToString("MMM dd, hh:mm tt")
            }).ToList();
        }

        private BiometricCapture FindCapture(string primaryCode, string fallbackCode)
        {
            using (var bioDb = new BiometricsContext())
            {
                bioDb.EnsureTable();

                foreach (var candidate in new[] { primaryCode, fallbackCode })
                {
                    if (!string.IsNullOrWhiteSpace(candidate) &&
                        BiometricCapture.TryParseCode(candidate.Trim(), out int parsedId))
                    {
                        var found = bioDb.BiometricCaptures.FirstOrDefault(c => c.CaptureId == parsedId);
                        if (found != null)
                        {
                            return found;
                        }
                    }
                }
            }

            return null;
        }

        private string ExtractGuardianFromAudit(int juvenileId)
        {
            try
            {
                string idStr = juvenileId.ToString();
                var log = db.AuditLogs
                    .Where(a => a.EntityType == "Juvenile" && a.EntityId == idStr && a.Details != null && a.Details.Contains("Guardian:"))
                    .OrderByDescending(a => a.AuditId)
                    .FirstOrDefault();

                if (log != null)
                {
                    int start = log.Details.IndexOf("Guardian:", StringComparison.OrdinalIgnoreCase);
                    if (start >= 0)
                    {
                        string after = log.Details.Substring(start + "Guardian:".Length).Trim();
                        int commaIdx = after.IndexOf(',');
                        return (commaIdx > 0 ? after.Substring(0, commaIdx) : after).Trim().TrimEnd('.');
                    }
                }
            }
            catch
            {
            }

            return string.Empty;
        }

        private void PopulateCapturePreviews(ManageProfileViewModel model, BiometricCapture capture)
        {
            if (capture == null)
            {
                return;
            }

            byte[] fingerBytes = capture.FingerprintImage ?? capture.FingerprintTemplate;
            model.HasFaceScan = capture.FacePhoto != null && capture.FacePhoto.Length > 0;
            model.HasFingerprintScan = fingerBytes != null && fingerBytes.Length > 0;
            model.FaceScanPreviewUrl = ToDataUri(capture.FacePhoto, capture.FacePhotoType, isFace: true);
            model.FingerprintScanPreviewUrl = ToDataUri(fingerBytes, "image/png", isFace: false);
        }

        private string ToDataUri(byte[] bytes, string mimeType, bool isFace)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return null;
            }

            if (bytes.Length <= 100)
            {
                return isFace ? DemoFaceSvgDataUri : DemoFingerSvgDataUri;
            }

            string safeMime = string.IsNullOrWhiteSpace(mimeType) ? "image/png" : mimeType;
            return "data:" + safeMime + ";base64," + Convert.ToBase64String(bytes);
        }

        private byte[] ReadUploadedBytes(HttpPostedFileBase file)
        {
            if (file == null || file.ContentLength <= 0)
            {
                return null;
            }

            using (var ms = new MemoryStream())
            {
                file.InputStream.CopyTo(ms);
                return ms.ToArray();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                db.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    public class OffenderQueueRow
    {
        public int QueueId { get; set; }
        public int? JuvenileId { get; set; }
        public string BiometricCode { get; set; }
        public string FullName { get; set; }
        public string BirthDateText { get; set; }
        public string Address { get; set; }
        public string RecordStatus { get; set; }
        public string QueuedAtText { get; set; }
    }

    public class ManageProfileViewModel
    {
        public string ActiveTab { get; set; } = "new"; // "new" or "existing"
        public bool OpenModal { get; set; }
        public bool IsReadOnly { get; set; }
        public int? QueueId { get; set; }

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

        public List<OffenderQueueRow> NewOffenders { get; set; } = new List<OffenderQueueRow>();
        public List<OffenderQueueRow> ExistingOffenders { get; set; } = new List<OffenderQueueRow>();
    }
}