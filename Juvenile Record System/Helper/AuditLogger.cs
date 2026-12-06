using System;
using System.Web;
using Juvenile_Record_System.Models;

namespace Juvenile_Record_System.Helpers
{
    public static class AuditLogger
    {
        public static void Log(string entityType, string entityId, string action, string details = null, int? userId = null)
        {
            try
            {
                int actorId = userId
                    ?? (HttpContext.Current?.Session?["UserId"] != null
                        ? Convert.ToInt32(HttpContext.Current.Session["UserId"])
                        : 0);

                if (actorId == 0) return;

                using (var db = new JuvenileContext())
                {
                    db.AuditLogs.Add(new AuditLog
                    {
                        UserId = actorId,
                        EntityType = entityType,   // "Officer" or "Permit"
                        EntityId = entityId,
                        Action = action,
                        Details = details,
                        CreatedAt = DateTime.Now
                    });

                    db.SaveChanges();
                }
            }
            catch
            {
                // Keep primary admin actions working even if logging fails
            }
        }
    }
}