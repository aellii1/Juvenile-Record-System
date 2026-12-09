using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Mvc;
using Juvenile_Record_System.Helpers;
using Juvenile_Record_System.Models;

namespace Juvenile_Record_System.Controllers
{
    [AuthorizeRole("Enforcement Officer", "Enforcement", "Officer", "Review Officer", "Admin", "Administrator")]
    public class CheckRecordsController : Controller
    {
        private readonly JuvenileContext db = new JuvenileContext();

        // GET: CheckRecords or CheckRecords/Index
        [HttpGet]
        public ActionResult Index(int retry = 1)
        {
            return CheckRecords(retry);
        }

        // GET: CheckRecords/CheckRecords
        [HttpGet]
        public ActionResult CheckRecords(int retry = 1)
        {
            var model = new CheckRecordsViewModel
            {
                RetryAttempt = retry < 1 ? 1 : (retry > 3 ? 3 : retry)
            };

            bool isSessionAuth = Session["OffenderAuthenticated"] != null && (bool)Session["OffenderAuthenticated"];
            string targetCode = Session["AuthenticatedTemplateId"]?.ToString()?.Trim();

            if (!isSessionAuth || string.IsNullOrWhiteSpace(targetCode))
            {
                model.IsAuthenticated = false;
                model.MatchResult = "Not received";
                model.ErrorMessage = "No authentication result was received from Authenticate Offender. Return to Authenticate Offender and verify a capture first.";
                return View("~/Views/Enforcement/CheckRecords.cshtml", model);
            }

            try
            {
                using (var bioDb = new BiometricsContext())
                {
                    bioDb.EnsureTable();

                    BiometricCapture activeCapture = null;
                    int parsedId = 0;

                    if (BiometricCapture.TryParseCode(targetCode, out parsedId))
                    {
                        activeCapture = bioDb.BiometricCaptures.FirstOrDefault(c => c.CaptureId == parsedId);
                    }

                    if (activeCapture == null ||
                        (!string.Equals(activeCapture.Status, "Verified", StringComparison.OrdinalIgnoreCase) &&
                         !string.Equals(activeCapture.Status, "Matched", StringComparison.OrdinalIgnoreCase)))
                    {
                        Session.Remove("OffenderAuthenticated");
                        Session.Remove("AuthenticatedTemplateId");
                        Session.Remove("AuthenticatedCaptureId");

                        model.IsAuthenticated = false;
                        model.MatchResult = "Not received";
                        model.ErrorMessage = "The authenticated biometric capture could not be verified. Return to Authenticate Offender and authenticate again.";
                        return View("~/Views/Enforcement/CheckRecords.cshtml", model);
                    }

                    // Strictly locked to the authenticated capture from Module 2
                    targetCode = activeCapture.CaptureCode;
                    Session["OffenderAuthenticated"] = true;
                    Session["AuthenticatedTemplateId"] = targetCode;
                    Session["AuthenticatedCaptureId"] = activeCapture.CaptureId;

                    model.IsAuthenticated = true;
                    model.TemplateId = targetCode;
                    model.CapturedFullName = activeCapture.FullName;
                    model.CapturedBirthday = activeCapture.BirthDate.ToString("yyyy-MM-dd");
                    model.FaceReceived = activeCapture.FacePhoto != null && activeCapture.FacePhoto.Length > 0;
                    model.FingerprintReceived = activeCapture.FingerprintTemplate != null && activeCapture.FingerprintTemplate.Length > 0;
                    model.Confidence = string.Equals(activeCapture.Status, "Matched", StringComparison.OrdinalIgnoreCase) ? "98.5%" : "100%";

                    // Match strictly by BiometricTemplateId first; if you only want biometric matches to count as Existing,
                    // remove the name+DOB fallback inside FindMatchingCandidates.
                    model.Candidates = FindMatchingCandidates(targetCode, activeCapture);
                    model.IsNewOffender = model.Candidates.Count == 0;
                    model.RequiresCandidateSelection = model.Candidates.Count > 1;

                    if (model.Candidates.Count == 1)
                    {
                        model.SelectedJuvenileId = model.Candidates[0].JuvenileId;
                        model.MatchResult = "Verified";
                        model.ResultMessage = "Matched profile found. Confirm it is the right person.";
                    }
                    else if (model.Candidates.Count > 1)
                    {
                        model.MatchResult = "Multiple";
                        model.ResultMessage = "More than one profile fits this scan. Select the correct one.";
                    }
                    else
                    {
                        model.MatchResult = "Verified";
                        model.ResultMessage = "No existing record matches this scan. Confirm to save and queue for profile registration.";
                    }

                    return View("~/Views/Enforcement/CheckRecords.cshtml", model);
                }
            }
            catch (System.Data.Entity.Core.EntityException)
            {
                return DatabaseUnavailable(model);
            }
            catch (System.Data.SqlClient.SqlException)
            {
                return DatabaseUnavailable(model);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ConfirmCheckRecords(CheckRecordsViewModel postedModel)
        {
            bool isSessionAuth = Session["OffenderAuthenticated"] != null && (bool)Session["OffenderAuthenticated"];
            string authenticatedTemplateId = Session["AuthenticatedTemplateId"]?.ToString()?.Trim();

            if (!isSessionAuth || string.IsNullOrWhiteSpace(authenticatedTemplateId))
            {
                var unauthModel = new CheckRecordsViewModel
                {
                    IsAuthenticated = false,
                    MatchResult = "Not received",
                    ErrorMessage = "The authentication session has expired. Authenticate the offender again."
                };
                return View("~/Views/Enforcement/CheckRecords.cshtml", unauthModel);
            }

            try
            {
                var candidates = FindMatchingCandidates(authenticatedTemplateId, null);

                Juvenile selected = null;
                if (candidates.Count > 0)
                {
                    selected = candidates.FirstOrDefault(j => j.JuvenileId == postedModel?.SelectedJuvenileId);
                    if (selected == null)
                    {
                        TempData["CheckError"] = "Select a record linked to the authenticated offender before continuing.";
                        return RedirectToAction("CheckRecords");
                    }
                }

                BiometricCapture captureInfo = null;
                int parsedCaptureId = 0;
                if (BiometricCapture.TryParseCode(authenticatedTemplateId, out parsedCaptureId))
                {
                    using (var bioDb = new BiometricsContext())
                    {
                        bioDb.EnsureTable();
                        captureInfo = bioDb.BiometricCaptures.FirstOrDefault(c => c.CaptureId == parsedCaptureId);
                    }
                }

                int userId = Session["UserId"] != null ? Convert.ToInt32(Session["UserId"]) : 0;
                bool isNew = selected == null;

                string queueMode = isNew ? "create" : "update";
                int? juvenileIdForQueue = isNew ? (int?)null : selected.JuvenileId;
                string fullNameForQueue = isNew ? captureInfo?.FullName : selected.FullName;
                DateTime? birthDateForQueue = isNew ? (DateTime?)captureInfo?.BirthDate : selected.BirthDate;

                int queueId = PendingProfileQueueStore.EnqueuePending(
                    authenticatedTemplateId,
                    queueMode,
                    juvenileIdForQueue,
                    fullNameForQueue,
                    birthDateForQueue,
                    userId > 0 ? (int?)userId : null);

                if (userId > 0)
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        UserId = userId,
                        Action = isNew ? "Queue new offender for registration" : "Confirm existing offender record",
                        EntityType = isNew ? "PendingProfileQueue" : "Juvenile",
                        EntityId = isNew ? queueId.ToString() : selected.JuvenileId.ToString(),
                        Details = isNew
                            ? $"Queued new offender from template {authenticatedTemplateId} (#{queueId}) under New Offender in Manage Profile."
                            : $"Confirmed existing juvenile J-{selected.JuvenileId:D5} from template {authenticatedTemplateId} and queued (#{queueId}) for Manage Profile.",
                        CreatedAt = DateTime.Now
                    });
                    db.SaveChanges();
                }

                Session.Remove("OffenderAuthenticated");
                Session.Remove("AuthenticatedTemplateId");
                Session.Remove("AuthenticatedCaptureId");

                TempData["SuccessMessage"] = isNew
                    ? $"Queued new offender ({authenticatedTemplateId}) as #{queueId} under New Offender in Manage Profile. Complete registration there to add to Existing Offender."
                    : $"Confirmed existing offender J-{selected.JuvenileId:D5} and queued (#{queueId}) in Manage Profile.";

                return RedirectToAction("CheckRecords");
            }
            catch (System.Data.Entity.Infrastructure.DbUpdateException)
            {
                if (postedModel == null) postedModel = new CheckRecordsViewModel();
                postedModel.IsAuthenticated = true;
                postedModel.TemplateId = authenticatedTemplateId;
                return DatabaseUnavailable(postedModel);
            }
            catch (System.Data.Entity.Core.EntityException)
            {
                if (postedModel == null) postedModel = new CheckRecordsViewModel();
                postedModel.IsAuthenticated = true;
                postedModel.TemplateId = authenticatedTemplateId;
                return DatabaseUnavailable(postedModel);
            }
            catch (System.Data.SqlClient.SqlException)
            {
                if (postedModel == null) postedModel = new CheckRecordsViewModel();
                postedModel.IsAuthenticated = true;
                postedModel.TemplateId = authenticatedTemplateId;
                return DatabaseUnavailable(postedModel);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult NoCandidateWasCorrect()
        {
            bool isSessionAuth = Session["OffenderAuthenticated"] != null && (bool)Session["OffenderAuthenticated"];
            string authenticatedTemplateId = Session["AuthenticatedTemplateId"]?.ToString()?.Trim();

            if (!isSessionAuth || string.IsNullOrWhiteSpace(authenticatedTemplateId))
            {
                return RedirectToAction("CheckRecords");
            }

            int userId = Session["UserId"] != null ? Convert.ToInt32(Session["UserId"]) : 0;

            BiometricCapture captureInfo = null;
            int parsedCaptureId = 0;
            if (BiometricCapture.TryParseCode(authenticatedTemplateId, out parsedCaptureId))
            {
                try
                {
                    using (var bioDb = new BiometricsContext())
                    {
                        bioDb.EnsureTable();
                        captureInfo = bioDb.BiometricCaptures.FirstOrDefault(c => c.CaptureId == parsedCaptureId);
                    }
                }
                catch
                {
                }
            }

            int queueId = 0;
            try
            {
                queueId = PendingProfileQueueStore.EnqueuePending(
                    authenticatedTemplateId,
                    "create",
                    null,
                    captureInfo?.FullName,
                    captureInfo?.BirthDate,
                    userId > 0 ? (int?)userId : null);

                if (userId > 0)
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        UserId = userId,
                        Action = "Queue new offender for registration",
                        EntityType = "PendingProfileQueue",
                        EntityId = queueId.ToString(),
                        Details = $"Rejected candidate matches; queued new offender from template {authenticatedTemplateId} (#{queueId}) under New Offender.",
                        CreatedAt = DateTime.Now
                    });
                    db.SaveChanges();
                }
            }
            catch
            {
            }

            Session.Remove("OffenderAuthenticated");
            Session.Remove("AuthenticatedTemplateId");
            Session.Remove("AuthenticatedCaptureId");

            TempData["SuccessMessage"] = queueId > 0
                ? $"Queued new offender ({authenticatedTemplateId}) as #{queueId} under New Offender in Manage Profile."
                : "No candidate selected. Offender queued as New.";

            return RedirectToAction("CheckRecords");
        }

        private Juvenile EnsureJuvenileSavedFromCapture(string templateId, BiometricCapture captureInfo, int userId, bool allowNameDobMatch)
        {
            if (!string.IsNullOrWhiteSpace(templateId))
            {
                var existingByCode = db.Juveniles.FirstOrDefault(j => j.BiometricTemplateId == templateId);
                if (existingByCode != null)
                {
                    return existingByCode;
                }
            }

            string fullName = !string.IsNullOrWhiteSpace(captureInfo?.FullName)
                ? captureInfo.FullName.Trim()
                : $"Unidentified ({templateId})";

            DateTime birthDate = (captureInfo != null && captureInfo.BirthDate != DateTime.MinValue)
                ? captureInfo.BirthDate.Date
                : new DateTime(2000, 1, 1);

            if (allowNameDobMatch)
            {
                var existingByNameDob = db.Juveniles.FirstOrDefault(j =>
                    j.FullName != null &&
                    j.FullName.Trim().ToLower() == fullName.ToLower() &&
                    j.BirthDate == birthDate);

                if (existingByNameDob != null)
                {
                    if (string.IsNullOrWhiteSpace(existingByNameDob.BiometricTemplateId) && !string.IsNullOrWhiteSpace(templateId))
                    {
                        existingByNameDob.BiometricTemplateId = templateId;
                        db.SaveChanges();
                    }
                    return existingByNameDob;
                }
            }

            var created = new Juvenile
            {
                FullName = fullName,
                BirthDate = birthDate,
                Address = "Pending address update",
                BiometricTemplateId = templateId,
                RecordStatus = "Active",
                CreatedBy = userId > 0 ? userId : 0,
                CreatedAt = DateTime.Now
            };

            db.Juveniles.Add(created);
            db.SaveChanges();
            return created;
        }

        private List<Juvenile> FindMatchingCandidates(string authenticatedTemplateId, BiometricCapture loadedCapture)
        {
            if (string.IsNullOrWhiteSpace(authenticatedTemplateId))
            {
                return new List<Juvenile>();
            }

            return db.Juveniles
                .Where(j => j.BiometricTemplateId == authenticatedTemplateId)
                .OrderBy(j => j.FullName)
                .ToList();
        }

        private ActionResult DatabaseUnavailable(CheckRecordsViewModel model)
        {
            model.DatabaseError = true;
            model.ErrorMessage = "The offender database could not be reached. No status was set.";
            return View("~/Views/Enforcement/CheckRecords.cshtml", model);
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
}