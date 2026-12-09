using System.Collections.Generic;

namespace Juvenile_Record_System.Models
{
    public class ProcessPenaltyViewModel
    {
        public string Status { get; set; } = "Ready";
        public string OfficerName { get; set; }
        public string TerminalName { get; set; } = "Not configured";
        public string DbError { get; set; }
        public int? SelectedJuvenileId { get; set; }
        public int? SelectedViolationId { get; set; }
        public List<JuvenileOptionItem> Juveniles { get; set; } = new List<JuvenileOptionItem>();
    }

    public class JuvenileOptionItem
    {
        public int JuvenileId { get; set; }
        public string FullName { get; set; }
    }
}