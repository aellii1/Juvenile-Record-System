using Juvenile_Record_System.Helpers;
using Juvenile_Record_System.Models;
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Data.SqlClient;
using System.Linq;
using System.Web.Mvc;

namespace Juvenile_Record_System.Controllers
{
    [AuthorizeRole("Enforcement Officer", "Review Officer",
                   "Admin", "Administrator")]
    public class ProcessPenaltyController : Controller
    {
        private JuvenileContext db = new JuvenileContext();

        private const string ViewPath =
            "~/Views/Enforcement/ProcessPenalty.cshtml";

        private bool CanProcessPenalty()
        {
            string role = Convert.ToString(Session["RoleName"]);

            if (Session["UserId"] == null)
                return false;

            if (role == "Admin" || role == "Administrator")
                return true;

            var permits = Session["AllowedPermits"] as string[];

            return role == "Review Officer" &&
                   permits != null &&
                   permits.Contains("ProcessPenalty");
        }

        [HttpGet]
        public ActionResult Index()
        {
            if (!CanProcessPenalty())
                return new HttpStatusCodeResult(403);

            try
            {
                var rawJuveniles = db.Juveniles
                    .Where(j => j.RecordStatus == "Active")
                    .OrderBy(j => j.FullName)
                    .Select(j => new
                    {
                        JuvenileId = j.JuvenileId,
                        FullName = j.FullName
                    })
                    .ToList();

                ViewBag.Juveniles = rawJuveniles
                    .Select(j => new Juvenile
                    {
                        JuvenileId = j.JuvenileId,
                        FullName = j.FullName
                    })
                    .ToList();

                ViewBag.DbError = null;
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException?.InnerException ?? ex.InnerException ?? ex;
                System.Diagnostics.Debug.WriteLine(ex);
                ViewBag.Juveniles = new List<Juvenile>();
                ViewBag.DbError = "Could not load active juveniles: " + inner.Message;
            }

            ViewBag.OfficerName =
                Convert.ToString(Session["FullName"]);

            return View(ViewPath);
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
                    violationId = v.ViolationId,
                    description = v.Description,
                    violationDate = v.ViolationDate,
                    status = v.Status
                })
                .ToList()
                .Select(v => new
                {
                    v.violationId,
                    v.description,
                    violationDate =
                        v.violationDate.ToString("yyyy-MM-dd"),
                    v.status
                })
                .ToList();

            return Json(violations,
                JsonRequestBehavior.AllowGet);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Process(
            int? juvenileId,
            int? violationId,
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

            if (actionType == "draft")
            {
                return Json(new
                {
                    success = false,
                    message = "Draft saving is not yet available."
                });
            }

            if (actionType != "confirm")
            {
                return Json(new
                {
                    success = false,
                    message = "Invalid action."
                });
            }

            if (!juvenileId.HasValue ||
                !violationId.HasValue)
            {
                return Json(new
                {
                    success = false,
                    message = "Please select a juvenile and violation."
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

            if (!allowedPenalties.Contains(penaltyType) ||
                !allowedUnits.Contains(durationUnit))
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

            conditions = conditions ?? new string[0];

            if (conditions.Any(c =>
                !allowedConditions.Contains(c)))
            {
                return Json(new
                {
                    success = false,
                    message = "Invalid penalty conditions."
                });
            }

            int officerId;

            if (!int.TryParse(
                Convert.ToString(Session["UserId"]),
                out officerId))
            {
                return Json(new
                {
                    success = false,
                    message = "Please log in again."
                });
            }

            var officer = db.Users.Find(officerId);

            if (officer == null ||
                !string.Equals(
                    officer.AccountStatus,
                    "Active",
                    StringComparison.OrdinalIgnoreCase))
            {
                return Json(new
                {
                    success = false,
                    message = "Your account is not active."
                });
            }

            try
            {
                string selectedConditions =
                    string.Join(", ", conditions.Distinct());

                int affected = db.Database.ExecuteSqlCommand(
                    @"UPDATE dbo.violations
                      SET penalty_type = @type,
                          penalty_duration = @duration,
                          duration_unit = @unit,
                          conditions = @conditions,
                          remarks = @remarks,
                          penalty_date = GETDATE(),
                          processed_by = @officer,
                          status = 'Reviewed'
                      WHERE violation_id = @violation
                        AND juvenile_id = @juvenile
                        AND status = 'Recorded'
                        AND EXISTS (
                            SELECT 1
                            FROM dbo.juveniles j
                            WHERE j.juvenile_id = @juvenile
                            AND j.record_status = 'Active'
                        )",

                    new SqlParameter("@type", penaltyType),
                    new SqlParameter("@duration", duration.Value),
                    new SqlParameter("@unit", durationUnit),
                    new SqlParameter("@conditions", selectedConditions),
                    new SqlParameter("@remarks", remarks ?? ""),
                    new SqlParameter("@officer", officerId),
                    new SqlParameter("@violation", violationId.Value),
                    new SqlParameter("@juvenile", juvenileId.Value)
                );

                if (affected != 1)
                {
                    return Json(new
                    {
                        success = false,
                        message = "Violation unavailable or already processed."
                    });
                }

                return Json(new
                {
                    success = true,
                    message = "Penalty confirmed and saved successfully!"
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);

                return Json(new
                {
                    success = false,
                    message = "Unable to save penalty. Please contact the administrator."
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