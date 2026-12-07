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
        public ActionResult CheckRecords()
        {
            bool authenticated = Session["OffenderAuthenticated"] is bool && (bool)Session["OffenderAuthenticated"];
            var model = new CheckRecordsViewModel { IsAuthenticated = authenticated };

            if (!authenticated || Session["AuthenticatedTemplateId"] == null)
            {
                model.ErrorMessage = "The offender has not been authenticated. Authenticate the offender before checking records.";
                return View("~/Views/Enforcement/CheckRecords.cshtml", model);
            }

            string authenticatedTemplateId = Session["AuthenticatedTemplateId"].ToString().Trim();
            if (string.IsNullOrWhiteSpace(authenticatedTemplateId))
            {
                model.ErrorMessage = "The authentication result did not include a template ID. Please authenticate the offender again.";
                return View("~/Views/Enforcement/CheckRecords.cshtml", model);
            }

            try
            {
                model.Candidates = db.Juveniles
                    .Where(j => j.BiometricTemplateId == authenticatedTemplateId)
                    .OrderBy(j => j.FullName)
                    .ToList();

                model.IsNewOffender = model.Candidates.Count == 0;
                model.RequiresCandidateSelection = model.Candidates.Count > 1;
                if (model.Candidates.Count == 1)
                {
                    model.SelectedJuvenileId = model.Candidates[0].JuvenileId;
                }
                model.ResultMessage = model.IsNewOffender
                    ? "Authentication succeeded, but no offender record is linked to this template. The result is New."
                    : model.Candidates.Count == 1
                        ? "An existing offender record was found. Confirm that it belongs to the authenticated offender."
                        : "Multiple records are linked to this template. Select the correct record before continuing.";

                return View("~/Views/Enforcement/CheckRecords.cshtml", model);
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
            bool authenticated = Session["OffenderAuthenticated"] is bool && (bool)Session["OffenderAuthenticated"];
            string authenticatedTemplateId = Session["AuthenticatedTemplateId"]?.ToString()?.Trim();
            if (!authenticated || string.IsNullOrWhiteSpace(authenticatedTemplateId))
            {
                postedModel.ErrorMessage = "The authentication session has expired. Authenticate the offender again.";
                postedModel.IsAuthenticated = false;
                return View("~/Views/Enforcement/CheckRecords.cshtml", postedModel);
            }

            try
            {
                var candidates = db.Juveniles
                    .Where(j => j.BiometricTemplateId == authenticatedTemplateId)
                    .OrderBy(j => j.FullName)
                    .ToList();

                Juvenile selected = null;
                if (candidates.Count == 0)
                {
                    if (postedModel.SelectedJuvenileId.HasValue)
                    {
                        postedModel.ErrorMessage = "The selected record is no longer available. Check the records again.";
                        return RenderCheckRecords(authenticatedTemplateId, postedModel.ErrorMessage, postedModel.SelectedJuvenileId);
                    }
                }
                else
                {
                    selected = candidates.FirstOrDefault(j => j.JuvenileId == postedModel.SelectedJuvenileId);
                    if (selected == null)
                    {
                        postedModel.ErrorMessage = "Select a record linked to the authenticated offender before continuing.";
                        return RenderCheckRecords(authenticatedTemplateId, postedModel.ErrorMessage, postedModel.SelectedJuvenileId);
                    }
                }

                int userId = Convert.ToInt32(Session["UserId"]);
                db.AuditLogs.Add(new AuditLog
                {
                    UserId = userId,
                    Action = "Check offender records",
                    EntityType = "Juvenile",
                    EntityId = selected == null ? null : selected.JuvenileId.ToString(),
                    Details = selected == null
                        ? "Authenticated template had no linked offender record; classified as New."
                        : "Authenticated template matched an existing offender record; officer confirmed the selection."
                });
                db.SaveChanges();

                Session.Remove("OffenderAuthenticated");
                Session.Remove("AuthenticatedTemplateId");

                if (selected == null)
                {
                    TempData["SuccessMessage"] = "New offender confirmed. Continue with profile registration.";
                    return RedirectToAction("ManageProfile", "Enforcement", new { mode = "new" });
                }

                TempData["SuccessMessage"] = "Existing offender confirmed. Continue with profile review or update.";
                return RedirectToAction("ManageProfile", "Enforcement", new { juvenileId = selected.JuvenileId, mode = "edit" });
            }
            catch (System.Data.Entity.Infrastructure.DbUpdateException)
            {
                return DatabaseUnavailable(postedModel);
            }
            catch (System.Data.Entity.Core.EntityException)
            {
                return DatabaseUnavailable(postedModel);
            }
            catch (System.Data.SqlClient.SqlException)
            {
                return DatabaseUnavailable(postedModel);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult NoCandidateWasCorrect()
        {
            Session.Remove("OffenderAuthenticated");
            Session.Remove("AuthenticatedTemplateId");
            TempData["SuccessMessage"] = "No candidate was confirmed. Please authenticate the offender again.";
            return RedirectToAction("AuthOffender");
        }

        private ActionResult RenderCheckRecords(string templateId, string errorMessage, int? selectedJuvenileId)
        {
            var model = new CheckRecordsViewModel
            {
                IsAuthenticated = true,
                ErrorMessage = errorMessage,
                SelectedJuvenileId = selectedJuvenileId
            };

            try
            {
                model.Candidates = db.Juveniles
                    .Where(j => j.BiometricTemplateId == templateId)
                    .OrderBy(j => j.FullName)
                    .ToList();
                model.IsNewOffender = model.Candidates.Count == 0;
                model.RequiresCandidateSelection = model.Candidates.Count > 1;
                model.ResultMessage = model.IsNewOffender
                    ? "No linked record was found. The result is New."
                    : "Select and confirm the correct existing record.";
                return View("~/Views/Enforcement/CheckRecords.cshtml", model);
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

        private ActionResult DatabaseUnavailable(CheckRecordsViewModel model)
        {
            model.DatabaseError = true;
            model.ErrorMessage = "The offender database is unavailable right now. No result was confirmed; please try again later.";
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