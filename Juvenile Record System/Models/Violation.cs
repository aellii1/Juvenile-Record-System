
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Juvenile_Record_System.Models
{
    [Table("violations")]
    public class Violation
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Column("violation_id")]
        public int ViolationId { get; set; }

        [Column("juvenile_id")]
        public int JuvenileId { get; set; }

        [Column("violation_date", TypeName = "date")]
        [DataType(DataType.Date)]
        public DateTime ViolationDate { get; set; }

        [Required]
        [Column("description", TypeName = "varchar(max)")]
        public string Description { get; set; }

        [Required]
        [StringLength(20)]
        [Column("status")]
        public string Status { get; set; } = "Recorded";

        [Column("recorded_by")]
        public int? RecordedBy { get; set; }

        [Column("created_at")]
        public DateTime CreatedAt { get; set; } = DateTime.Now;


        [StringLength(100)]
        [Column("penalty_type", TypeName = "varchar")]
        public string PenaltyType { get; set; }

        [Column("penalty_duration")]
        public int? PenaltyDuration { get; set; }

        [StringLength(20)]
        [Column("duration_unit", TypeName = "varchar")]
        public string DurationUnit { get; set; }

        [Column("conditions")]
        public string Conditions { get; set; }

        [Column("remarks")]
        public string Remarks { get; set; }

        [Column("penalty_date", TypeName = "datetime")]
        public DateTime? PenaltyDate { get; set; }

        [Column("processed_by")]
        public int? ProcessedBy { get; set; }

        // RELATIONSHIPS

        [ForeignKey("JuvenileId")]
        public virtual Juvenile Juvenile { get; set; }

        [ForeignKey("RecordedBy")]
        public virtual User Recorder { get; set; }

        [ForeignKey("ProcessedBy")]
        public virtual User Processor { get; set; }
    }
}
