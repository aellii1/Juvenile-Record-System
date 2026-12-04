# Scan Face ID & Biometrics: setup notes

This module captures the person's basic info, a face photo (laptop webcam) and a fingerprint
(AS608 sensor through a CH340 USB-to-TTL adapter), saves them as a **BIO-TMP-xxxxx** capture,
and then opens **Authenticate Offender**.

## 1. Hardware

Wire the AS608 to the CH340 adapter (check the labels printed on your module, wire colors vary):

| AS608 pin   | CH340 pin |
|-------------|-----------|
| V+ / VCC    | 3.3V (use 5V only if your module's listing says it is 5V) |
| TX          | RXD       |
| RX          | TXD       |
| GND         | GND       |
| TCH / WAK, VA / 3.3VT | not connected |

Plug the adapter into the laptop and install the CH340 driver if Windows doesn't. It shows up in
Device Manager under **Ports (COM & LPT)** as "USB-SERIAL CH340 (COMx)".

Close SFGDemo / Arduino Serial Monitor before using the web app: only one program can use the COM port at a time.

## 2. Settings (Web.config)

```xml
<add key="FingerprintComPort" value="auto" />      <!-- or e.g. COM5 -->
<add key="FingerprintBaudRate" value="57600" />    <!-- AS608 default -->
<add key="FingerprintUploadImage" value="true" />  <!-- false = no fingerprint picture, faster -->
```

## 3. Database

A new table `biometric_captures` is created automatically the first time you submit
(script also in `App_Data/CreateBiometricCaptures.sql`). Existing tables are not changed.

## 4. Running

Run the project from Visual Studio (IIS Express, `https://localhost:44366`), log in as an
Enforcement Officer, and open **Scan Face ID & Biometrics** in the sidebar. Allow camera access
when the browser asks. The camera only works on `https://` or `localhost`.

Scanning a fingerprint: click **Scan Fingerprint**, place the finger, lift it, place the same
finger again. Getting the fingerprint picture takes about 5 seconds after the second scan.

### Test mode (no scanner)

Add `?simulate=1` to the page address, e.g. `https://localhost:44366/Enforcement/ScanBiometrics?simulate=1`.
The scanner badge shows **Test Mode** and scans return a fake fingerprint. This only works on your own
computer while running from Visual Studio, so it can't be used on a real deployment.

## 5. For the Authenticate Offender module

Submit redirects to `Enforcement/AuthOffender?captureId=BIO-TMP-00012`
(`TempData["BiometricCaptureId"]` also holds the number).

```csharp
// Load the capture
BiometricCapture.TryParseCode(Request.QueryString["captureId"], out int id);
using (var db = new BiometricsContext())
{
    var capture = db.BiometricCaptures.Find(id);
    // capture.FullName, BirthDate, Gender, FingerName, FingerprintTemplate, Status, JuvenileId
}

// Show the images
<img src="@Url.Action("Photo", "ScanBiometrics", new { id = 12 })" />
<img src="@Url.Action("Fingerprint", "ScanBiometrics", new { id = 12 })" />

// Compare two saved fingerprints (score of about 50+ usually means the same finger)
int score = As608Scanner.Use(s => s.CompareTemplates(templateA, templateB));

// Scan a live finger and compare it with a saved fingerprint
int score = As608Scanner.Use(s => s.ScanAndCompare(savedTemplate, TimeSpan.FromSeconds(15)));
```

When a capture is matched or linked, set `capture.JuvenileId` and `capture.Status` (for example "Matched") and save.
