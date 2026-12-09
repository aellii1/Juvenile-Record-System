using Juvenile_Record_System.Helpers;
using Juvenile_Record_System.Models;
using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using System.Web.Mvc;

namespace Juvenile_Record_System.Controllers
{
    [AuthorizeRole("Enforcement Officer", "Enforcement", "Officer", "Review Officer", "Admin", "Administrator")]
    public class ProcessPenaltyController : Controller
    {
        private JuvenileContext db = new JuvenileContext();

        private const string ViewPath = "~/Views/Enforcement/ProcessPenalty.cshtml";

        private bool HasPermit(string permitName)
        {
            var rawPermits = Session["AllowedPermits"];
            if (rawPermits == null) return false;

            if (rawPermits is string[] arr)
                return arr.Any(p => string.Equals(p?.Trim(), permitName, StringComparison.OrdinalIgnoreCase));

            if (rawPermits is IEnumerable<string> seq)
                return seq.Any(p => string.Equals(p?.Trim(), permitName, StringComparison.OrdinalIgnoreCase));

            if (rawPermits is string str)
                return str.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries)
                          .Any(p => string.Equals(p.Trim(), permitName, StringComparison.OrdinalIgnoreCase));

            return false;
        }

        private bool CanProcessPenalty()
        {
            if (Session["UserId"] == null)
                return false;

            string role = (Convert.ToString(Session["RoleName"]) ?? string.Empty).Trim();

            if (string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(role, "Administrator", StringComparison.OrdinalIgnoreCase))
                return true;

            bool isAllowedRole =
                string.Equals(role, "Enforcement Officer", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(role, "Enforcement", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(role, "Officer", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(role, "Review Officer", StringComparison.OrdinalIgnoreCase);

            if (!isAllowedRole)
                return false;

            if (Session["AllowedPermits"] != null)
                return HasPermit("ProcessPenalty");

            return true;
        }

        private void EnsurePenaltyColumnsExist()
        {
            db.Database.ExecuteSqlCommand(@"
                IF COL_LENGTH('dbo.violations', 'penalty_type') IS NULL
                    ALTER TABLE dbo.violations ADD penalty_type NVARCHAR(100) NULL;
                IF COL_LENGTH('dbo.violations', 'penalty_duration') IS NULL
                    ALTER TABLE dbo.violations ADD penalty_duration INT NULL;
                IF COL_LENGTH('dbo.violations', 'duration_unit') IS NULL
                    ALTER TABLE dbo.violations ADD duration_unit NVARCHAR(50) NULL;
                IF COL_LENGTH('dbo.violations', 'conditions') IS NULL
                    ALTER TABLE dbo.violations ADD conditions NVARCHAR(500) NULL;
                IF COL_LENGTH('dbo.violations', 'remarks') IS NULL
                    ALTER TABLE dbo.violations ADD remarks NVARCHAR(MAX) NULL;
                IF COL_LENGTH('dbo.violations', 'penalty_date') IS NULL
                    ALTER TABLE dbo.violations ADD penalty_date DATETIME NULL;
                IF COL_LENGTH('dbo.violations', 'processed_by') IS NULL
                    ALTER TABLE dbo.violations ADD processed_by INT NULL;
            ");
        }

        [HttpGet]
        public ActionResult Index(int? juvenileId = null, int? violationId = null)
        {
            if (!CanProcessPenalty())
                return new HttpStatusCodeResult(403);

            var vm = new ProcessPenaltyViewModel
            {
                Status = "Ready",
                OfficerName = Convert.ToString(Session["FullName"]) ?? "Officer",
                TerminalName = "Not configured",
                SelectedJuvenileId = juvenileId,
                SelectedViolationId = violationId
            };

            try
            {
                vm.Juveniles = db.Juveniles
                    .Where(j => j.RecordStatus == "Active")
                    .OrderBy(j => j.FullName)
                    .Select(j => new JuvenileOptionItem
                    {
                        JuvenileId = j.JuvenileId,
                        FullName = j.FullName
                    })
                    .ToList();

                vm.DbError = null;
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException?.InnerException ?? ex.InnerException ?? ex;
                System.Diagnostics.Debug.WriteLine(ex);
                vm.Status = "Error";
                vm.DbError = "Could not load active juveniles: " + inner.Message;
            }

            ViewBag.OfficerName = vm.OfficerName;
            ViewBag.DbError = vm.DbError;
            return View(ViewPath, vm);
        }

        [HttpGet]
        public ActionResult GetViolations(int juvenileId)
        {
            if (!CanProcessPenalty())
                return new HttpStatusCodeResult(403);

            Response.Cache.SetNoStore();

            var violations = db.Violations
                .Where(v => v.JuvenileId == juvenileId &&
                            v.Juvenile.RecordStatus == "Active" &&
                            v.Status == "Recorded")
                .OrderByDescending(v => v.ViolationDate)
                .Select(v => new
                {
                    v.ViolationId,
                    v.Description,
                    v.ViolationDate,
                    v.Status
                })
                .ToList()
                .Select(v => new
                {
                    violationId = v.ViolationId,
                    description = v.Description,
                    violationDate = v.ViolationDate.ToString("yyyy-MM-dd"),
                    status = v.Status
                })
                .ToList();

            return Json(violations, JsonRequestBehavior.AllowGet);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Process(
            int? juvenileId,
            string recordedViolation,
            string incident,
            string penaltyType,
            int? duration,
            string durationUnit,
            string[] conditions,
            string remarks,
            string actionType)
        {
            if (!CanProcessPenalty())
            {
                return Json(new
                {
                    success = false,
                    message = "You are not authorized to process penalties."
                });
            }

            if (actionType != "confirm" && actionType != "escalate")
            {
                return Json(new
                {
                    success = false,
                    message = "Invalid action."
                });
            }

            if (!juvenileId.HasValue ||
                string.IsNullOrWhiteSpace(recordedViolation) ||
                string.IsNullOrWhiteSpace(incident))
            {
                return Json(new
                {
                    success = false,
                    message = "Please enter the juvenile, incident, and recorded violation."
                });
            }

            string[] allowedPenalties =
            {
                "Community Service",
                "Restitution",
                "Supervision",
                "Educational Programs"
            };

            string[] allowedUnits =
            {
                "Hours",
                "Days",
                "Weeks",
                "Months"
            };

            string[] allowedConditions =
            {
                "Report to assigned officer",
                "Comply with curfews",
                "Attend mandatory counseling sessions"
            };

            string resolvedPenaltyType = string.IsNullOrWhiteSpace(penaltyType) ? "Supervision" : penaltyType.Trim();
            string resolvedUnit = string.IsNullOrWhiteSpace(durationUnit) ? "Days" : durationUnit.Trim();
            int resolvedDuration = duration.HasValue && duration.Value >= 1 ? duration.Value : 1;

            if (actionType == "confirm")
            {
                if (!allowedPenalties.Contains(resolvedPenaltyType) || !allowedUnits.Contains(resolvedUnit))
                {
                    return Json(new
                    {
                        success = false,
                        message = "Please select valid penalty terms."
                    });
                }

                if (!duration.HasValue || duration.Value < 1)
                {
                    return Json(new
                    {
                        success = false,
                        message = "Please enter a valid duration."
                    });
                }
            }

            conditions = conditions ?? new string[0];

            if (conditions.Any(c => !allowedConditions.Contains(c)))
            {
                return Json(new
                {
                    success = false,
                    message = "Invalid penalty conditions."
                });
            }

            if (!int.TryParse(Convert.ToString(Session["UserId"]), out int officerId))
            {
                return Json(new
                {
                    success = false,
                    message = "Please log in again."
                });
            }

            var officer = db.Users.Find(officerId);

            if (officer == null ||
                !string.Equals(officer.AccountStatus, "Active", StringComparison.OrdinalIgnoreCase))
            {
                return Json(new
                {
                    success = false,
                    message = "Your account is not active."
                });
            }

            try
            {
                EnsurePenaltyColumnsExist();

                string selectedConditions = string.Join(", ", conditions.Distinct());
                string targetStatus = actionType == "escalate" ? "For Review" : "Reviewed";
                string fullDescription = $"{recordedViolation.Trim()} - {incident.Trim()}";
                string escalationNote = string.IsNullOrWhiteSpace(remarks)
                    ? "[Escalated to Review Officer]"
                    : "[Escalated to Review Officer] " + remarks.Trim();
                string finalRemarks = actionType == "escalate" ? escalationNote : (remarks ?? string.Empty).Trim();

                int affected = db.Database.ExecuteSqlCommand(
                    @"INSERT INTO dbo.violations
                        (juvenile_id, description, violation_date, penalty_type, penalty_duration, duration_unit, conditions, remarks, penalty_date, processed_by, status)
                      SELECT
                        @juvenile, @description, GETDATE(), @type, @duration, @unit, @conditions, @remarks, GETDATE(), @officer, @status
                      FROM dbo.juveniles j
                      WHERE j.juvenile_id = @juvenile
                        AND j.record_status = 'Active'",
                    new SqlParameter("@juvenile", juvenileId.Value),
                    new SqlParameter("@description", fullDescription),
                    new SqlParameter("@type", resolvedPenaltyType),
                    new SqlParameter("@duration", resolvedDuration),
                    new SqlParameter("@unit", resolvedUnit),
                    new SqlParameter("@conditions", selectedConditions),
                    new SqlParameter("@remarks", finalRemarks),
                    new SqlParameter("@officer", officerId),
                    new SqlParameter("@status", targetStatus)
                );

                if (affected != 1)
                {
                    return Json(new
                    {
                        success = false,
                        message = "Selected juvenile is not active or could not be found."
                    });
                }

                try
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        UserId = officerId,
                        Action = actionType == "escalate"
                            ? $"Escalated penalty ({resolvedPenaltyType} - {resolvedDuration} {resolvedUnit})"
                            : $"Confirmed penalty ({resolvedPenaltyType} - {resolvedDuration} {resolvedUnit})",
                        EntityType = "Juvenile",
                        EntityId = juvenileId.Value.ToString(),
                        CreatedAt = DateTime.Now
                    });
                    db.SaveChanges();
                }
                catch
                {
                    // Do not fail penalty confirmation if audit log insert is optional
                }

                string successMsg = actionType == "escalate"
                    ? "Violation escalated to Review Officer and notification summary recorded."
                    : "Penalty confirmed, saved to database, and notification summary recorded!";

                return Json(new
                {
                    success = true,
                    message = successMsg
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                var inner = ex.InnerException?.InnerException ?? ex.InnerException ?? ex;

                return Json(new
                {
                    success = false,
                    message = "Unable to save penalty: " + inner.Message
                });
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
}