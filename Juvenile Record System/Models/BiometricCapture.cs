using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Juvenile_Record_System.Models
{
    /// <summary>
    /// One biometric capture from the "Scan Face ID &amp; Biometrics" module:
    /// basic info, face photo and fingerprint of the person stopped at the checkpoint.
    ///
    /// It starts as "Pending" and is handed to the Authenticate Offender module, which
    /// matches it against existing juveniles and fills in JuvenileId / Status.
    /// </summary>
    [Table("biometric_captures")]
    public class BiometricCapture
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Column("capture_id")]
        public int CaptureId { get; set; }

        [Required]
        [StringLength(100)]
        [Column("full_name")]
        public string FullName { get; set; }

        [Column("birth_date", TypeName = "date")]
        [DataType(DataType.Date)]
        public DateTime BirthDate { get; set; }

        [StringLength(10)]
        [Column("gender")]
        public string Gender { get; set; }

        /// <summary>Face photo (JPEG or PNG bytes).</summary>
        [Required]
        [Column("face_photo")]
        public byte[] FacePhoto { get; set; }

        [StringLength(30)]
        [Column("face_photo_type")]
        public string FacePhotoType { get; set; }

        [StringLength(30)]
        [Column("finger_name")]
        public string FingerName { get; set; }

        /// <summary>AS608 fingerprint template. Compare with As608Scanner.CompareTemplates / ScanAndCompare.</summary>
        [Required]
        [Column("fingerprint_template")]
        public byte[] FingerprintTemplate { get; set; }

        /// <summary>Picture of the fingerprint (PNG), for display only.</summary>
        [Column("fingerprint_image")]
        public byte[] FingerprintImage { get; set; }

        /// <summary>Pending, Matched, New Profile, ...</summary>
        [Required]
        [StringLength(20)]
        [Column("status")]
        public string Status { get; set; } = "Pending";

        /// <summary>Set by the Authenticate / Manage Profile modules once linked to a juvenile record.</summary>
        [Column("juvenile_id")]
        public int? JuvenileId { get; set; }

        [Column("captured_by")]
        public int? CapturedBy { get; set; }

        [Column("captured_at")]
        public DateTime CapturedAt { get; set; } = DateTime.Now;

        /// <summary>Display ID like BIO-TMP-00012.</summary>
        [NotMapped]
        public string CaptureCode
        {
            get { return FormatCode(CaptureId); }
        }

        public static string FormatCode(int captureId)
        {
            return "BIO-TMP-" + captureId.ToString("D5");
        }

        /// <summary>Accepts "BIO-TMP-00012" or just "12".</summary>
        public static bool TryParseCode(string code, out int captureId)
        {
            captureId = 0;
            if (string.IsNullOrWhiteSpace(code)) return false;
            string digits = code.Trim();
            if (digits.StartsWith("BIO-TMP-", StringComparison.OrdinalIgnoreCase))
            {
                digits = digits.Substring("BIO-TMP-".Length);
            }
            return int.TryParse(digits, out captureId) && captureId > 0;
        }
    }
}
