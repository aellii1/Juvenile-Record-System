using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Mvc;

namespace Juvenile_Record_System.Controllers
{
    public class JuvenilesController : Controller
    {
        private bool CanViewJuvenileRecords()
        {
            string role = (Session["RoleName"]?.ToString() ?? "").Trim();
            if (string.IsNullOrEmpty(role)) return false;

            if (role.Equals("Admin", StringComparison.OrdinalIgnoreCase) ||
                role.Equals("Administrator", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            int userId = Session["UserId"] != null ? Convert.ToInt32(Session["UserId"]) : 0;
            string[] permits = null;

            if (userId > 0)
            {
                var permitMap = System.Web.HttpRuntime.Cache["UserPermitMap"] as Dictionary<int, string[]>;
                if (permitMap != null && permitMap.TryGetValue(userId, out string[] cachedPermits))
                {
                    permits = cachedPermits;
                }
            }

            if (permits == null)
            {
                permits = Session["AllowedPermits"] as string[];
            }

            if (permits != null)
            {
                return permits.Contains("JuvenileRecords", StringComparer.OrdinalIgnoreCase);
            }

            return role.Equals("Review Officer", StringComparison.OrdinalIgnoreCase);
        }

        [HttpGet]
        public ActionResult Index(string search = "", string selectedId = "", string tab = "historical")
        {
            if (!CanViewJuvenileRecords())
            {
                return new HttpStatusCodeResult(403);
            }

            var vm = new JuvenileRecordsReviewViewModel
            {
                SearchQuery = search?.Trim() ?? "",
                ActiveTab = string.IsNullOrWhiteSpace(tab) ? "historical" : tab.ToLower(),
                IsDemoMode = true
            };

            List<HistoricalJuvenileItem> allRecords = GetDemoRecords();

            // Filter by Record ID or Juvenile Name
            if (!string.IsNullOrWhiteSpace(vm.SearchQuery))
            {
                vm.Records = allRecords
                    .Where(r =>
                        (!string.IsNullOrEmpty(r.RecordCode) && r.RecordCode.IndexOf(vm.SearchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(r.FullName) && r.FullName.IndexOf(vm.SearchQuery, StringComparison.OrdinalIgnoreCase) >= 0))
                    .ToList();
            }
            else
            {
                vm.Records = allRecords;
            }

            // Select matching record if available (null triggers 'Record Not Found')
            if (vm.Records.Any())
            {
                vm.SelectedRecord = !string.IsNullOrWhiteSpace(selectedId)
                    ? vm.Records.FirstOrDefault(r => r.RecordCode.Equals(selectedId, StringComparison.OrdinalIgnoreCase)) ?? vm.Records.First()
                    : vm.Records.First();
            }

            return View("~/Views/Enforcement/Juveniles.cshtml", vm);
        }

        private List<HistoricalJuvenileItem> GetDemoRecords()
        {
            string viewerName = Session["FullName"]?.ToString() ?? "Authorized reviewer";

            return new List<HistoricalJuvenileItem>
            {
                new HistoricalJuvenileItem
                {
                    JuvenileId = 1,
                    RecordCode = "JR-001",
                    FullName = "Juvenile Record A (Jamie Reyes)",
                    RecordStatus = "Active",
                    Birthday = "2010-04-18",
                    GuardianName = "Elena Reyes",
                    ResidentialAddress = "142 Mabini St., Cebu City",
                    RegistrationSummary = "Historical record available",
                    ViolationLogs = new List<ViolationLogItem>
                    {
                        new ViolationLogItem { Date = "2026-09-05", Violation = "Recorded incident", Status = "Reviewed" },
                        new ViolationLogItem { Date = "2026-08-12", Violation = "Previous violation", Status = "Closed" }
                    },
                    AuditTrails = new List<AuditTrailItem>
                    {
                        new AuditTrailItem { Timestamp = "2026-09-06", Action = "Record viewed", Actor = viewerName },
                        new AuditTrailItem { Timestamp = "2026-09-05", Action = "Violation logged", Actor = "Authorized staff" }
                    }
                },
                new HistoricalJuvenileItem
                {
                    JuvenileId = 2,
                    RecordCode = "JR-002",
                    FullName = "Juvenile Record B (Marco Santos)",
                    RecordStatus = "Active",
                    Birthday = "2009-11-03",
                    GuardianName = "Roberto Santos",
                    ResidentialAddress = "88 Colon St., Cebu City",
                    RegistrationSummary = "Historical record available",
                    ViolationLogs = new List<ViolationLogItem>
                    {
                        new ViolationLogItem { Date = "2026-07-21", Violation = "Curfew ordinance violation", Status = "Closed" }
                    },
                    AuditTrails = new List<AuditTrailItem>
                    {
                        new AuditTrailItem { Timestamp = "2026-07-22", Action = "Penalty processed", Actor = "Review Officer" },
                        new AuditTrailItem { Timestamp = "2026-07-21", Action = "Biometric profile registered", Actor = "Enforcement Officer" }
                    }
                },
                new HistoricalJuvenileItem
                {
                    JuvenileId = 3,
                    RecordCode = "JR-003",
                    FullName = "Juvenile Record C (Carlo Mendoza)",
                    RecordStatus = "Active",
                    Birthday = "2011-02-14",
                    GuardianName = "Teresa Mendoza",
                    ResidentialAddress = "19 Lahug Ave., Cebu City",
                    RegistrationSummary = "Historical record available",
                    // Empty logs demonstrate the 'No Logs Found' alternative flow
                    ViolationLogs = new List<ViolationLogItem>(),
                    AuditTrails = new List<AuditTrailItem>()
                }
            };
        }
    }

    public class JuvenileRecordsReviewViewModel
    {
        public string SearchQuery { get; set; }
        public string ActiveTab { get; set; }
        public bool IsDemoMode { get; set; }
        public List<HistoricalJuvenileItem> Records { get; set; } = new List<HistoricalJuvenileItem>();
        public HistoricalJuvenileItem SelectedRecord { get; set; }
    }

    public class HistoricalJuvenileItem
    {
        public int JuvenileId { get; set; }
        public string RecordCode { get; set; }
        public string FullName { get; set; }
        public string RecordStatus { get; set; }
        public string Birthday { get; set; }
        public string GuardianName { get; set; }
        public string ResidentialAddress { get; set; }
        public string RegistrationSummary { get; set; }
        public List<ViolationLogItem> ViolationLogs { get; set; } = new List<ViolationLogItem>();
        public List<AuditTrailItem> AuditTrails { get; set; } = new List<AuditTrailItem>();
    }

    public class ViolationLogItem
    {
        public string Date { get; set; }
        public string Violation { get; set; }
        public string Status { get; set; }
    }

    public class AuditTrailItem
    {
        public string Timestamp { get; set; }
        public string Action { get; set; }
        public string Actor { get; set; }
    }
}