using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Web.Mvc;
using Juvenile_Record_System.Models;
using Juvenile_Record_System.Helpers;

namespace Juvenile_Record_System.Controllers
{
    // Restrict access to Enforcement Officers and Admins
    [AuthorizeRole("Enforcement Officer", "Enforcement", "Officer", "Review Officer")]
    public class EnforcementController : Controller
    {
        private JuvenileContext db = new JuvenileContext();

        // GET: Enforcement/Index
        [HttpGet]
        public ActionResult Index(string period = "week")
        {
            string normalizedPeriod = (period ?? "week").Trim().ToLower();
            if (normalizedPeriod != "week" && normalizedPeriod != "month" && normalizedPeriod != "year")
            {
                normalizedPeriod = "week";
            }

            var vm = BuildDashboardData(normalizedPeriod);
            return View(vm);
        }

        // Module 1: Scan Face ID & Biometrics
        public ActionResult ScanBiometrics()
        {
            return View();
        }

        // Module 2: Authenticate Offender
        public ActionResult AuthOffender(string demo = "match", string biometricCode = null, string facePath = null, string fingerPath = null)
        {
            return RedirectToAction("Index", "AuthOffender", new { demo, biometricCode, facePath, fingerPath });
        }

            // Module 3: Check Offender Records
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
                    int parsedId;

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
                        model.ResultMessage = "No existing record matches this scan. Continue to register a new juvenile.";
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
                if (candidates.Count == 0)
                {
                    if (postedModel.SelectedJuvenileId.HasValue)
                    {
                        return RedirectToAction("CheckRecords");
                    }
                }
                else
                {
                    selected = candidates.FirstOrDefault(j => j.JuvenileId == postedModel.SelectedJuvenileId);
                    if (selected == null)
                    {
                        TempData["CheckError"] = "Select a record linked to the authenticated offender before continuing.";
                        return RedirectToAction("CheckRecords");
                    }
                }

                int userId = Session["UserId"] != null ? Convert.ToInt32(Session["UserId"]) : 0;
                if (userId > 0)
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        UserId = userId,
                        Action = "Check offender records",
                        EntityType = "Juvenile",
                        EntityId = selected == null ? authenticatedTemplateId : selected.JuvenileId.ToString(),
                        Details = selected == null
                            ? $"Template {authenticatedTemplateId} had no linked offender record; classified as New."
                            : $"Template {authenticatedTemplateId} matched existing offender J-{selected.JuvenileId:D5}; officer confirmed selection.",
                        CreatedAt = DateTime.Now
                    });
                    db.SaveChanges();
                }

                Session.Remove("OffenderAuthenticated");
                Session.Remove("AuthenticatedTemplateId");
                Session.Remove("AuthenticatedCaptureId");

                if (selected == null)
                {
                    TempData["SuccessMessage"] = "New offender confirmed. Continue with profile registration.";
                    return RedirectToAction("ManageProfile", "Enforcement", new { biometricCode = authenticatedTemplateId, mode = "create" });
                }

                TempData["SuccessMessage"] = "Existing offender confirmed. Continue with profile review or update.";
                return RedirectToAction("ManageProfile", "Enforcement", new { biometricCode = authenticatedTemplateId, mode = "update", juvenileId = selected.JuvenileId });
            }
            catch (System.Data.Entity.Infrastructure.DbUpdateException)
            {
                postedModel.IsAuthenticated = true;
                postedModel.TemplateId = authenticatedTemplateId;
                return DatabaseUnavailable(postedModel);
            }
            catch (System.Data.Entity.Core.EntityException)
            {
                postedModel.IsAuthenticated = true;
                postedModel.TemplateId = authenticatedTemplateId;
                return DatabaseUnavailable(postedModel);
            }
            catch (System.Data.SqlClient.SqlException)
            {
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

            try
            {
                if (userId > 0)
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        UserId = userId,
                        Action = "Check offender records",
                        EntityType = "Juvenile",
                        EntityId = authenticatedTemplateId,
                        Details = "Officer rejected candidate matches and classified the offender as New.",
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

            TempData["SuccessMessage"] = "No candidate selected. Continuing as a new offender registration.";
            return RedirectToAction("ManageProfile", "Enforcement", new { biometricCode = authenticatedTemplateId, mode = "create" });
        }

        private List<Juvenile> FindMatchingCandidates(string authenticatedTemplateId, BiometricCapture loadedCapture)
        {
            var matches = db.Juveniles
                .Where(j => j.BiometricTemplateId == authenticatedTemplateId)
                .OrderBy(j => j.FullName)
                .ToList();

            if (matches.Count > 0)
            {
                return matches;
            }

            BiometricCapture capture = loadedCapture;
            int parsedId;
            if (capture == null && BiometricCapture.TryParseCode(authenticatedTemplateId, out parsedId))
            {
                using (var bioDb = new BiometricsContext())
                {
                    capture = bioDb.BiometricCaptures.FirstOrDefault(c => c.CaptureId == parsedId);
                }
            }

            if (capture != null && !string.IsNullOrWhiteSpace(capture.FullName))
            {
                string normName = capture.FullName.Trim().ToLower();
                DateTime dob = capture.BirthDate.Date;

                matches = db.Juveniles
                    .Where(j => j.FullName != null &&
                                j.FullName.Trim().ToLower() == normName &&
                                j.BirthDate == dob)
                    .OrderBy(j => j.FullName)
                    .ToList();
            }

            return matches;
        }

        private ActionResult DatabaseUnavailable(CheckRecordsViewModel model)
        {
            model.DatabaseError = true;
            model.ErrorMessage = "The offender database could not be reached. No status was set.";
            return View("~/Views/Enforcement/CheckRecords.cshtml", model);
        }

        // Module 4: Manage Offender Profile (Create New or Update Existing)
        public ActionResult ManageProfile(string biometricCode = null, string mode = null)
        {
            return RedirectToAction("Index", "ManageProfile", new { biometricCode, mode });
        }

        [HttpGet]
        public ActionResult Juveniles()
        {
            return RedirectToAction("Index", "Juveniles");
        }

        [HttpGet]
        public ActionResult JuvenileRecords()
        {
            return RedirectToAction("Index", "Juveniles");
        }

        // Dashboard Statistics & Summarized Officer Activity Feed
        private EnforcementDashboardViewModel BuildDashboardData(string period)
        {
            string currentOfficer = Session["FullName"]?.ToString() ?? Session["Username"]?.ToString() ?? "Officer";
            int currentUserId = Session["UserId"] != null ? Convert.ToInt32(Session["UserId"]) : 0;

            var vm = new EnforcementDashboardViewModel
            {
                SelectedPeriod = period,
                OfficerName = currentOfficer,
                RecentOfficerActions = LoadRecentOfficerActions(currentUserId)
            };

            if (period == "month")
            {
                vm.PeriodLabel = "This Month (Last 4 Weeks)";
                vm.TotalJuvenileRecords = 148;
                vm.RecordsDelta = "+14% vs last month";
                vm.CheckpointScans = 412;
                vm.ScansDelta = "+22% vs last month";
                vm.RecordedIncidents = 29;
                vm.IncidentsDelta = "-6% vs last month";
                vm.BiometricEnrollments = 136;
                vm.EnrollmentRate = "91.9% enrolled";

                vm.ChartLabels = new[] { "Week 1", "Week 2", "Week 3", "Week 4" };
                vm.NewRecordsSeries = new[] { 31, 38, 35, 44 };
                vm.ScansSeries = new[] { 92, 105, 98, 117 };
                vm.IncidentsSeries = new[] { 9, 7, 8, 5 };
            }
            else if (period == "year")
            {
                vm.PeriodLabel = "This Year (2026)";
                vm.TotalJuvenileRecords = 1284;
                vm.RecordsDelta = "+19% vs 2025";
                vm.CheckpointScans = 3890;
                vm.ScansDelta = "+28% vs 2025";
                vm.RecordedIncidents = 246;
                vm.IncidentsDelta = "-11% vs 2025";
                vm.BiometricEnrollments = 1195;
                vm.EnrollmentRate = "93.1% enrolled";

                vm.ChartLabels = new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
                vm.NewRecordsSeries = new[] { 88, 95, 102, 98, 110, 106, 115, 112, 108, 118, 114, 118 };
                vm.ScansSeries = new[] { 260, 285, 310, 295, 330, 320, 345, 338, 325, 360, 352, 370 };
                vm.IncidentsSeries = new[] { 26, 24, 22, 21, 20, 19, 21, 20, 18, 19, 18, 18 };
            }
            else
            {
                vm.PeriodLabel = "This Week (Mon – Sun)";
                vm.TotalJuvenileRecords = 38;
                vm.RecordsDelta = "+5 vs last week";
                vm.CheckpointScans = 114;
                vm.ScansDelta = "+18% vs last week";
                vm.RecordedIncidents = 7;
                vm.IncidentsDelta = "-2 vs last week";
                vm.BiometricEnrollments = 35;
                vm.EnrollmentRate = "92.1% enrolled";

                vm.ChartLabels = new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
                vm.NewRecordsSeries = new[] { 4, 6, 5, 7, 8, 5, 3 };
                vm.ScansSeries = new[] { 14, 18, 15, 20, 22, 16, 9 };
                vm.IncidentsSeries = new[] { 1, 1, 0, 2, 2, 1, 0 };
            }

            return vm;
        }

        private List<OfficerActivitySummary> LoadRecentOfficerActions(int currentUserId)
        {
            try
            {
                var recentLogs = db.AuditLogs
                    .Where(a => a.UserId != currentUserId)
                    .OrderByDescending(a => a.AuditId)
                    .Take(5)
                    .ToList();

                if (recentLogs.Any())
                {
                    return recentLogs.Select(a => new OfficerActivitySummary
                    {
                        OfficerName = a.UserId > 0 ? $"Officer U-{a.UserId:D3}" : "System Admin",
                        Summary = string.IsNullOrWhiteSpace(a.EntityId)
                            ? $"{a.Action} performed."
                            : $"{a.Action} ({a.EntityType} #{a.EntityId}).",
                        TimeAgo = FormatTimeAgo(a.CreatedAt),
                        Category = string.IsNullOrWhiteSpace(a.EntityType) ? "Activity" : a.EntityType
                    }).ToList();
                }
            }
            catch
            {
                // Fallback to summarized demo activity notifications if AuditLogs query fails
            }

            return new List<OfficerActivitySummary>
            {
                new OfficerActivitySummary
                {
                    OfficerName = "Ofc. Marco Santos",
                    Summary = "Verified biometric identity for JR-002.",
                    TimeAgo = "8 mins ago",
                    Category = "Verification"
                },
                new OfficerActivitySummary
                {
                    OfficerName = "Ofc. Elena Reyes",
                    Summary = "Registered new juvenile profile JR-014.",
                    TimeAgo = "32 mins ago",
                    Category = "Profile"
                },
                new OfficerActivitySummary
                {
                    OfficerName = "Ofc. Rafael Cruz",
                    Summary = "Checked offender record status for JR-005.",
                    TimeAgo = "1 hour ago",
                    Category = "Records"
                },
                new OfficerActivitySummary
                {
                    OfficerName = "Ofc. Carlo Mendoza",
                    Summary = "Updated guardian contact info on JR-009.",
                    TimeAgo = "3 hours ago",
                    Category = "Update"
                },
                new OfficerActivitySummary
                {
                    OfficerName = "Ofc. Bianca Lim",
                    Summary = "Completed biometric scan at Checkpoint #2.",
                    TimeAgo = "Yesterday",
                    Category = "Biometrics"
                }
            };
        }

        private string FormatTimeAgo(DateTime? createdAt)
        {
            if (!createdAt.HasValue) return "Recent";

            var span = DateTime.Now - createdAt.Value;
            if (span.TotalMinutes < 1) return "Just now";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} mins ago";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours} hours ago";
            if (span.TotalDays < 2) return "Yesterday";
            return createdAt.Value.ToString("MMM dd, yyyy");
        }

        // Action Filter to automatically populate profile variables for the layout header/sidebar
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

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                db.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    public class EnforcementDashboardViewModel
    {
        public string SelectedPeriod { get; set; }
        public string PeriodLabel { get; set; }
        public string OfficerName { get; set; }

        public int TotalJuvenileRecords { get; set; }
        public string RecordsDelta { get; set; }
        public int CheckpointScans { get; set; }
        public string ScansDelta { get; set; }
        public int RecordedIncidents { get; set; }
        public string IncidentsDelta { get; set; }
        public int BiometricEnrollments { get; set; }
        public string EnrollmentRate { get; set; }

        public string[] ChartLabels { get; set; }
        public int[] NewRecordsSeries { get; set; }
        public int[] ScansSeries { get; set; }
        public int[] IncidentsSeries { get; set; }

        public List<OfficerActivitySummary> RecentOfficerActions { get; set; } = new List<OfficerActivitySummary>();
    }

    public class OfficerActivitySummary
    {
        public string OfficerName { get; set; }
        public string Summary { get; set; }
        public string TimeAgo { get; set; }
        public string Category { get; set; }
    }
}