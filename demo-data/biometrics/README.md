# Sample juvenile intake

| Field | Example |
| --- | --- |
| Reference | DEMO-INTAKE-001 |
| Full name | Jamie Sample |
| Date of birth | 2012-04-18 |
| Gender | Female |
| Finger | Right Index Finger |
| Intake status | Pending |
| Intake time | 8 December 2026, 8:30 a.m. Philippine time |

The information is fictional. The images are generated illustrations for testing display and data handoff. The fingerprint image is a preview fixture, and the sample contains no usable biometric template.

| Face preview | Fingerprint preview |
| --- | --- |
| ![Fictional portrait](face-preview.png) | ![Simulated fingerprint](fingerprint-preview.png) |

Use [intake.json](intake.json) with the two PNG files as inputs for a review-screen test. These files are examples in Git. To preview capture in the local MVC app, open **Scan Face ID & Biometrics**, add `?simulate=1` to the page URL in Debug mode, upload the face PNG, and click **Scan Fingerprint**. That uses the app's simulated scanner and stops at preview. A real capture requires the USB reader and stays in your local database.
