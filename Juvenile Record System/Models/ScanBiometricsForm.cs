using System;
using System.Collections.Generic;

namespace Juvenile_Record_System.Models
{
    /// <summary>
    /// Values shown on the Scan Biometrics page. Only used to refill the form
    /// when a submit fails, so the officer doesn't have to start over.
    /// </summary>
    public class ScanBiometricsForm
    {
        public static readonly string[] Fingers =
        {
            "Right Thumb", "Right Index Finger", "Right Middle Finger", "Right Ring Finger", "Right Little Finger",
            "Left Thumb", "Left Index Finger", "Left Middle Finger", "Left Ring Finger", "Left Little Finger"
        };

        public string FullName { get; set; }
        public DateTime? BirthDate { get; set; }
        public string Gender { get; set; }
        public string Finger { get; set; } = "Right Index Finger";

        /// <summary>Face photo as a data URL (data:image/jpeg;base64,...).</summary>
        public string FacePhoto { get; set; }

        /// <summary>Token of the fingerprint waiting in the session, if any.</summary>
        public string FingerprintToken { get; set; }

        /// <summary>Fingerprint picture as a data URL, if any.</summary>
        public string FingerprintImage { get; set; }

        public List<string> Errors { get; set; } = new List<string>();
    }

    /// <summary>A scanned fingerprint kept in the session until the form is submitted.</summary>
    [Serializable]
    public class PendingFingerprint
    {
        public string Token { get; set; }
        public string Finger { get; set; }
        public byte[] Template { get; set; }
        public bool Simulated { get; set; }
        public byte[] ImagePng { get; set; }
    }
}
