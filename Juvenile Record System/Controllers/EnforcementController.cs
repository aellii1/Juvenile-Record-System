using System;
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
        public ActionResult Index()
        {
            return View();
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
            // Authentication is passed by Angelo's module through server-side session state.
            // A query-string template ID alone is not proof that authentication succeeded.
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

                // Consume the authentication result so it cannot be reused for a later check.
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

                // Generate initials for the avatar circle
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
}
