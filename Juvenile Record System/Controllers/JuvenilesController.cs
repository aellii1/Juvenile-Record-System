using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Mvc;
using Juvenile_Record_System.Models;

namespace Juvenile_Record_System.Controllers
{
    public class JuvenilesController : Controller
    {
        private readonly JuvenileContext _db = new JuvenileContext();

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
                IsDemoMode = false
            };

            List<HistoricalJuvenileItem> allRecords = LoadAllJuvenileRecordsFromDatabase();

            // Filter by Record ID (e.g., J-00001 or 1) or Juvenile Name
            if (!string.IsNullOrWhiteSpace(vm.SearchQuery))
            {
                string q = vm.SearchQuery.Trim();
                string numericCandidate = q.TrimStart('j', 'J', '-').TrimStart('0');
                if (string.IsNullOrEmpty(numericCandidate) && q.All(c => c == '0' || char.ToLower(c) == 'j' || c == '-'))
                {
                    numericCandidate = "0";
                }

                allRecords = allRecords
                    .Where(r =>
                        (!string.IsNullOrEmpty(r.RecordCode) && r.RecordCode.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(numericCandidate) && r.JuvenileId.ToString().Equals(numericCandidate, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(r.FullName) && r.FullName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                    .ToList();
            }

            vm.Records = allRecords;

            // Select matching record if available (null triggers 'Record Not Found')
            if (vm.Records.Any())
            {
                string selNumeric = (selectedId ?? "").Trim().TrimStart('j', 'J', '-').TrimStart('0');
                if (string.IsNullOrEmpty(selNumeric) && !string.IsNullOrWhiteSpace(selectedId) &&
                    selectedId.Trim().All(c => c == '0' || char.ToLower(c) == 'j' || c == '-'))
                {
                    selNumeric = "0";
                }

                vm.SelectedRecord = !string.IsNullOrWhiteSpace(selectedId)
                    ? vm.Records.FirstOrDefault(r =>
                        (!string.IsNullOrEmpty(r.RecordCode) && r.RecordCode.Equals(selectedId.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(selNumeric) && r.JuvenileId.ToString().Equals(selNumeric, StringComparison.OrdinalIgnoreCase)))
                      ?? vm.Records.First()
                    : vm.Records.First();
            }

            return View("~/Views/Enforcement/Juveniles.cshtml", vm);
        }

        private List<HistoricalJuvenileItem> LoadAllJuvenileRecordsFromDatabase()
        {
            var rows = _db.Database.SqlQuery<JuvenileDbRow>(@"
                SELECT
                    juvenile_id           AS JuvenileId,
                    full_name             AS FullName,
                    birth_date            AS BirthDate,
                    address               AS Address,
                    record_status         AS RecordStatus,
                    biometric_template_id AS BiometricTemplateId
                FROM dbo.juveniles
                ORDER BY juvenile_id ASC
            ").ToList();

            if (!rows.Any())
            {
                return new List<HistoricalJuvenileItem>();
            }

            // Load related tables safely so minor schema differences don't break live record loading
            var allViolations = TryLoadViolations();
            var allAuditLogs = TryLoadAuditLogs();
            var guardiansList = TryLoadGuardians();

            var items = new List<HistoricalJuvenileItem>();

            foreach (var j in rows)
            {
                string recordCode = $"J-{j.JuvenileId:D5}";
                string guardianName = ResolveGuardianName(guardiansList, j.JuvenileId);
                var mappedViolations = MapViolationsForJuvenile(allViolations, j.JuvenileId);
                var mappedAudits = MapAuditLogsForJuvenile(allAuditLogs, j.JuvenileId, recordCode);

                string regSummary = !string.IsNullOrWhiteSpace(j.BiometricTemplateId)
                    ? $"Database record available (Biometric ID: {j.BiometricTemplateId})"
                    : "Database record available";

                items.Add(new HistoricalJuvenileItem
                {
                    JuvenileId = j.JuvenileId,
                    RecordCode = recordCode,
                    FullName = j.FullName,
                    RecordStatus = string.IsNullOrWhiteSpace(j.RecordStatus) ? "Active" : j.RecordStatus,
                    Birthday = j.BirthDate.ToString("yyyy-MM-dd"),
                    GuardianName = guardianName,
                    ResidentialAddress = j.Address,
                    RegistrationSummary = regSummary,
                    ViolationLogs = mappedViolations,
                    AuditTrails = mappedAudits
                });
            }

            return items;
        }

        private List<Violation> TryLoadViolations()
        {
            try
            {
                return _db.Violations.ToList();
            }
            catch
            {
                return new List<Violation>();
            }
        }

        private List<AuditLog> TryLoadAuditLogs()
        {
            try
            {
                return _db.AuditLogs.ToList();
            }
            catch
            {
                return new List<AuditLog>();
            }
        }

        private List<Guardian> TryLoadGuardians()
        {
            try
            {
                return _db.Guardians.ToList();
            }
            catch
            {
                return new List<Guardian>();
            }
        }

        private string ResolveGuardianName(List<Guardian> guardiansList, int juvenileId)
        {
            if (guardiansList == null || !guardiansList.Any())
            {
                return "Not recorded";
            }

            var juvenileProp = typeof(Guardian).GetProperty("JuvenileId");
            if (juvenileProp != null)
            {
                var match = guardiansList.FirstOrDefault(g =>
                {
                    var val = juvenileProp.GetValue(g);
                    return val != null && Convert.ToInt32(val) == juvenileId;
                });

                if (match != null)
                {
                    var nameProp = typeof(Guardian).GetProperty("FullName")
                                   ?? typeof(Guardian).GetProperty("GuardianName")
                                   ?? typeof(Guardian).GetProperty("Name");
                    var nameVal = nameProp?.GetValue(match)?.ToString();
                    if (!string.IsNullOrWhiteSpace(nameVal))
                    {
                        return nameVal;
                    }
                }
            }

            return "Not recorded";
        }

        private List<ViolationLogItem> MapViolationsForJuvenile(List<Violation> allViolations, int juvenileId)
        {
            var mapped = new List<ViolationLogItem>();
            if (allViolations == null || !allViolations.Any())
            {
                return mapped;
            }

            var vJuvProp = typeof(Violation).GetProperty("JuvenileId");
            if (vJuvProp == null)
            {
                return mapped;
            }

            foreach (var v in allViolations)
            {
                var val = vJuvProp.GetValue(v);
                if (val != null && Convert.ToInt32(val) == juvenileId)
                {
                    var dateVal = typeof(Violation).GetProperty("ViolationDate")?.GetValue(v)
                                 ?? typeof(Violation).GetProperty("DateRecorded")?.GetValue(v)
                                 ?? typeof(Violation).GetProperty("CreatedAt")?.GetValue(v);

                    string formattedDate = dateVal is DateTime dt
                        ? dt.ToString("yyyy-MM-dd")
                        : (dateVal?.ToString() ?? "");

                    string violationText = typeof(Violation).GetProperty("ViolationType")?.GetValue(v)?.ToString()
                                         ?? typeof(Violation).GetProperty("ViolationName")?.GetValue(v)?.ToString()
                                         ?? typeof(Violation).GetProperty("Description")?.GetValue(v)?.ToString()
                                         ?? "Recorded violation";

                    string statusText = typeof(Violation).GetProperty("Status")?.GetValue(v)?.ToString() ?? "Recorded";

                    mapped.Add(new ViolationLogItem
                    {
                        Date = formattedDate,
                        Violation = violationText,
                        Status = statusText
                    });
                }
            }

            return mapped;
        }

        private List<AuditTrailItem> MapAuditLogsForJuvenile(List<AuditLog> allAuditLogs, int juvenileId, string recordCode)
        {
            var mapped = new List<AuditTrailItem>();
            if (allAuditLogs == null || !allAuditLogs.Any())
            {
                return mapped;
            }

            foreach (var a in allAuditLogs)
            {
                var tsVal = typeof(AuditLog).GetProperty("Timestamp")?.GetValue(a)
                            ?? typeof(AuditLog).GetProperty("CreatedAt")?.GetValue(a)
                            ?? typeof(AuditLog).GetProperty("ActionDate")?.GetValue(a);

                string tsFormatted = tsVal is DateTime adt
                    ? adt.ToString("yyyy-MM-dd HH:mm")
                    : (tsVal?.ToString() ?? "");

                string actionText = typeof(AuditLog).GetProperty("Action")?.GetValue(a)?.ToString()
                                    ?? typeof(AuditLog).GetProperty("Activity")?.GetValue(a)?.ToString()
                                    ?? typeof(AuditLog).GetProperty("Details")?.GetValue(a)?.ToString()
                                    ?? "System activity";

                string actorText = typeof(AuditLog).GetProperty("PerformedBy")?.GetValue(a)?.ToString()
                                   ?? typeof(AuditLog).GetProperty("UserName")?.GetValue(a)?.ToString()
                                   ?? typeof(AuditLog).GetProperty("Actor")?.GetValue(a)?.ToString()
                                   ?? "System";

                var targetIdProp = typeof(AuditLog).GetProperty("JuvenileId") ?? typeof(AuditLog).GetProperty("RecordId");
                bool matchesJuvenile = targetIdProp != null && Convert.ToInt32(targetIdProp.GetValue(a) ?? 0) == juvenileId;
                bool mentionsRecord = actionText.IndexOf(recordCode, StringComparison.OrdinalIgnoreCase) >= 0
                                      || actionText.IndexOf(juvenileId.ToString(), StringComparison.OrdinalIgnoreCase) >= 0;

                if (matchesJuvenile || mentionsRecord)
                {
                    mapped.Add(new AuditTrailItem
                    {
                        Timestamp = tsFormatted,
                        Action = actionText,
                        Actor = actorText
                    });
                }
            }

            return mapped;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _db.Dispose();
            }
            base.Dispose(disposing);
        }

        private class JuvenileDbRow
        {
            public int JuvenileId { get; set; }
            public string FullName { get; set; }
            public DateTime BirthDate { get; set; }
            public string Address { get; set; }
            public string RecordStatus { get; set; }
            public string BiometricTemplateId { get; set; }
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