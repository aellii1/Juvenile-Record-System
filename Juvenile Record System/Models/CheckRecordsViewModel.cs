using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Juvenile_Record_System.Models
{
    public class CheckRecordsViewModel
    {
        public bool IsAuthenticated { get; set; }
        public bool DatabaseError { get; set; }
        public string ErrorMessage { get; set; }
        public bool IsNewOffender { get; set; }
        public bool RequiresCandidateSelection { get; set; }
        public string ResultMessage { get; set; }
        public IList<Juvenile> Candidates { get; set; } = new List<Juvenile>();

        [Required(ErrorMessage = "Select the correct offender record.")]
        public int? SelectedJuvenileId { get; set; }
    }
}
