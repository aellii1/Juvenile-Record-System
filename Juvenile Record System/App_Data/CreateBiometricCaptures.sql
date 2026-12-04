-- Table for the Scan Face ID & Biometrics module.
-- The app creates this automatically on first use (see Models/BiometricsContext.cs),
-- so you only need to run this by hand if you manage the database manually.

IF OBJECT_ID(N'dbo.biometric_captures', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.biometric_captures
    (
        capture_id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_biometric_captures PRIMARY KEY,
        full_name            NVARCHAR(100)  NOT NULL,
        birth_date           DATE           NOT NULL,
        gender               NVARCHAR(10)   NULL,
        face_photo           VARBINARY(MAX) NOT NULL,
        face_photo_type      NVARCHAR(30)   NULL,
        finger_name          NVARCHAR(30)   NULL,
        fingerprint_template VARBINARY(MAX) NOT NULL,
        fingerprint_image    VARBINARY(MAX) NULL,
        status               NVARCHAR(20)   NOT NULL CONSTRAINT DF_biometric_captures_status DEFAULT (N'Pending'),
        juvenile_id          INT            NULL,
        captured_by          INT            NULL,
        captured_at          DATETIME       NOT NULL CONSTRAINT DF_biometric_captures_captured_at DEFAULT (GETDATE())
    );

    -- Links to existing tables. Skipped quietly if those tables look different.
    BEGIN TRY
        ALTER TABLE dbo.biometric_captures ADD CONSTRAINT FK_biometric_captures_juveniles
            FOREIGN KEY (juvenile_id) REFERENCES dbo.juveniles (juvenile_id);
    END TRY
    BEGIN CATCH
    END CATCH;

    BEGIN TRY
        ALTER TABLE dbo.biometric_captures ADD CONSTRAINT FK_biometric_captures_users
            FOREIGN KEY (captured_by) REFERENCES dbo.users (user_id);
    END TRY
    BEGIN CATCH
    END CATCH;
END
GO
