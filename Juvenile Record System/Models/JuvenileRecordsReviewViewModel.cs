using System;
using System.Collections.Generic;

namespace Juvenile_Record_System.Controllers
{
    public class JuvenileRecordsReviewViewModel
    {
        public string ActiveTab { get; set; } = "historical"; // historical | violations | audit
        public string Period { get; set; } = "all"; // all | week | month | year
        public string SearchQuery { get; set; }
        public string DbError { get; set; }
        public List<JuvenileReviewSummaryItem> Records { get; set; } = new List<JuvenileReviewSummaryItem>();
        public JuvenileReviewDetailItem SelectedRecord { get; set; }
    }

    public class JuvenileReviewSummaryItem
    {
        public int JuvenileId { get; set; }
        public string RecordCode { get; set; }
        public string FullName { get; set; }
        public string RecordStatus { get; set; }
        public DateTime? RecordedDate { get; set; }
    }

    public class JuvenileReviewDetailItem
    {
        public int JuvenileId { get; set; }
        public string RecordCode { get; set; }
        public string RecordStatus { get; set; }
        public string FullName { get; set; }
        public string Birthday { get; set; }
        public string GuardianName { get; set; }
        public string RegistrationSummary { get; set; }
        public string ResidentialAddress { get; set; }
        public List<JuvenileViolationLogItem> ViolationLogs { get; set; } = new List<JuvenileViolationLogItem>();
        public List<JuvenileAuditTrailItem> AuditTrails { get; set; } = new List<JuvenileAuditTrailItem>();
    }

    public class JuvenileViolationLogItem
    {
        public string Date { get; set; }
        public string Violation { get; set; }
        public string Status { get; set; }
    }

    public class JuvenileAuditTrailItem
    {
        public string Timestamp { get; set; }
        public string Action { get; set; }
        public string Actor { get; set; }
    }
}