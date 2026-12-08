using System.Collections.Generic;

namespace Juvenile_Record_System.Models
{
    public class VerifiedCaptureOption
    {
        public string CaptureCode { get; set; }
        public string DisplayLabel { get; set; }
    }

    public class CheckRecordsViewModel
    {
        public bool IsAuthenticated { get; set; }
        public bool DatabaseError { get; set; }
        public bool IsNewOffender { get; set; }
        public bool RequiresCandidateSelection { get; set; }

        public string ErrorMessage { get; set; }
        public string ResultMessage { get; set; }

        // Read-only authentication summary from Module 2
        public bool FaceReceived { get; set; }
        public bool FingerprintReceived { get; set; }
        public string MatchResult { get; set; } = "Not received";
        public string TemplateId { get; set; }
        public string Confidence { get; set; }
        public int RetryAttempt { get; set; } = 1;

        // Verified captures queue from Module 2 (Verified / Matched)
        public string CapturedFullName { get; set; }
        public string CapturedBirthday { get; set; }
        public List<VerifiedCaptureOption> VerifiedCaptures { get; set; } = new List<VerifiedCaptureOption>();

        public int? SelectedJuvenileId { get; set; }
        public List<Juvenile> Candidates { get; set; } = new List<Juvenile>();
    }
}
