using Juvenile_Record_System.Helpers;
using Juvenile_Record_System.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Mvc;

namespace Juvenile_Record_System.Controllers
{
    [AuthorizeRole("Enforcement Officer", "Enforcement", "Officer", "Review Officer", "Admin", "Administrator")]
    public class JuvenilesController : Controller
    {
        private JuvenileContext db = new JuvenileContext();

        [HttpGet]
        public ActionResult Index(string search = null, string selectedId = null, string tab = "historical", string period = "all")
        {
            string normalizedTab = (tab ?? "historical").Trim().ToLower();
            if (normalizedTab != "historical" && normalizedTab != "violations" && normalizedTab != "audit")
            {
                normalizedTab = "historical";
            }

            string normalizedPeriod = (period ?? "all").Trim().ToLower();
            if (normalizedPeriod != "all" && normalizedPeriod != "week" && normalizedPeriod != "month" && normalizedPeriod != "year")
            {
                normalizedPeriod = "all";
            }

            string trimmedSearch = (search ?? string.Empty).Trim();

            var vm = new JuvenileRecordsReviewViewModel
            {
                ActiveTab = normalizedTab,
                Period = normalizedPeriod,
                SearchQuery = trimmedSearch
            };

            try
            {
                DateTime now = DateTime.Now;
                DateTime? cutoffDate = null;

                if (normalizedPeriod == "week")
                {
                    cutoffDate = now.AddDays(-7);
                }
                else if (normalizedPeriod == "month")
                {
                    cutoffDate = now.AddMonths(-1);
                }
                else if (normalizedPeriod == "year")
                {
                    cutoffDate = now.AddYears(-1);
                }

                // Load all juveniles first so period/search filtering works safely with nullable/varying dates
                var allJuveniles = db.Juveniles
                    .OrderByDescending(j => j.JuvenileId)
                    .ToList();

                if (cutoffDate.HasValue)
                {
                    allJuveniles = allJuveniles.Where(j =>
                    {
                        DateTime? dt = TryGetJuvenileDate(j);
                        return !dt.HasValue || dt.Value >= cutoffDate.Value;
                    }).ToList();
                }

                if (!string.IsNullOrWhiteSpace(trimmedSearch))
                {
                    string q = trimmedSearch.ToLower();
                    allJuveniles = allJuveniles.Where(j =>
                    {
                        string code = FormatRecordCode(j.JuvenileId).ToLower();
                        string altCode = $"jr-{j.JuvenileId:d3}";
                        string name = (j.FullName ?? string.Empty).ToLower();
                        return code.Contains(q) || altCode.Contains(q) || name.Contains(q) || j.JuvenileId.ToString().Contains(q);
                    }).ToList();
                }

                vm.Records = allJuveniles.Select(j => new JuvenileReviewSummaryItem
                {
                    JuvenileId = j.JuvenileId,
                    RecordCode = FormatRecordCode(j.JuvenileId),
                    FullName = j.FullName,
                    RecordStatus = string.IsNullOrWhiteSpace(j.RecordStatus) ? "Active" : j.RecordStatus,
                    RecordedDate = TryGetJuvenileDate(j)
                }).ToList();

                var chosenEntity = allJuveniles.FirstOrDefault(j =>
                    string.Equals(FormatRecordCode(j.JuvenileId), selectedId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals($"JR-{j.JuvenileId:D3}", selectedId, StringComparison.OrdinalIgnoreCase) ||
                    j.JuvenileId.ToString() == selectedId)
                    ?? allJuveniles.FirstOrDefault();

                if (chosenEntity != null)
                {
                    vm.SelectedRecord = BuildDetailItem(chosenEntity, cutoffDate);
                }
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException?.InnerException ?? ex.InnerException ?? ex;
                System.Diagnostics.Debug.WriteLine(ex);
                vm.DbError = "Could not load juvenile records: " + inner.Message;
            }

            return View("~/Views/Enforcement/Juveniles.cshtml", vm);
        }

        private JuvenileReviewDetailItem BuildDetailItem(Juvenile j, DateTime? cutoffDate)
        {
            string code = FormatRecordCode(j.JuvenileId);
            DateTime? regDate = TryGetJuvenileDate(j);

            var rawViolations = db.Violations
             .Where(v => v.JuvenileId == j.JuvenileId)
             .OrderByDescending(v => v.ViolationDate)
             .ToList();

            if (cutoffDate.HasValue)
            {
                rawViolations = rawViolations.Where(v => v.ViolationDate >= cutoffDate.Value).ToList();
            }

            var violationLogs = rawViolations.Select(v => new JuvenileViolationLogItem
            {
                Date = v.ViolationDate.ToString("yyyy-MM-dd"),
                Violation = v.Description,
                Status = string.IsNullOrWhiteSpace(v.Status) ? "Recorded" : v.Status
            }).ToList();

            var auditTrails = new List<JuvenileAuditTrailItem>();

            try
            {
                string idStr = j.JuvenileId.ToString();
                var logs = db.AuditLogs
                    .Where(a => a.EntityId == idStr || a.EntityId == code)
                    .OrderByDescending(a => a.AuditId)
                    .Take(20)
                    .ToList();

                if (cutoffDate.HasValue)
                {
                    logs = logs.Where(a => a.CreatedAt >= cutoffDate.Value).ToList();
                }

                auditTrails = logs.Select(a => new JuvenileAuditTrailItem
                {
                    Timestamp = a.CreatedAt != default(DateTime) ? a.CreatedAt.ToString("yyyy-MM-dd HH:mm") : "Recent",
                    Action = string.IsNullOrWhiteSpace(a.EntityType) ? a.Action : $"{a.Action} ({a.EntityType})",
                    Actor = a.UserId > 0 ? $"User U-{a.UserId:D3}" : "System"
                }).ToList();
            }
            catch
            {
                // Fallback if AuditLogs query isn't applicable
            }

            if (!auditTrails.Any())
            {
                auditTrails.Add(new JuvenileAuditTrailItem
                {
                    Timestamp = regDate.HasValue ? regDate.Value.ToString("yyyy-MM-dd HH:mm") : DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                    Action = $"Juvenile profile logged ({code})",
                    Actor = Convert.ToString(Session["FullName"]) ?? "System"
                });
            }

            return new JuvenileReviewDetailItem
            {
                JuvenileId = j.JuvenileId,
                RecordCode = code,
                RecordStatus = string.IsNullOrWhiteSpace(j.RecordStatus) ? "Active" : j.RecordStatus,
                FullName = j.FullName,
                Birthday = TryGetBirthDate(j),
                GuardianName = TryGetGuardian(j),
                RegistrationSummary = regDate.HasValue ? $"Logged {regDate.Value:MMM dd, yyyy}" : "Logged in system",
                ResidentialAddress = TryGetAddress(j),
                ViolationLogs = violationLogs,
                AuditTrails = auditTrails
            };
        }

        private string FormatRecordCode(int id)
        {
            return $"J-{id:D5}";
        }

        private DateTime? TryGetJuvenileDate(Juvenile j)
        {
            var prop = j.GetType().GetProperty("CreatedAt")
                       ?? j.GetType().GetProperty("DateRegistered")
                       ?? j.GetType().GetProperty("DateCreated");
            if (prop != null && prop.GetValue(j) is DateTime dt)
            {
                return dt;
            }
            return null;
        }

        private string TryGetBirthDate(Juvenile j)
        {
            var prop = j.GetType().GetProperty("BirthDate") ?? j.GetType().GetProperty("DateOfBirth");
            if (prop != null && prop.GetValue(j) is DateTime dt)
            {
                return dt.ToString("yyyy-MM-dd");
            }
            return "Not recorded";
        }

        private string TryGetGuardian(Juvenile j)
        {
            var prop = j.GetType().GetProperty("GuardianName") ?? j.GetType().GetProperty("ParentGuardian");
            var val = prop?.GetValue(j)?.ToString();
            return string.IsNullOrWhiteSpace(val) ? "Not recorded" : val;
        }

        private string TryGetAddress(Juvenile j)
        {
            var prop = j.GetType().GetProperty("Address") ?? j.GetType().GetProperty("ResidentialAddress");
            var val = prop?.GetValue(j)?.ToString();
            return string.IsNullOrWhiteSpace(val) ? "Not recorded" : val;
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