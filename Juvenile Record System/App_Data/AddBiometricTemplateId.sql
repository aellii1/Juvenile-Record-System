/*
    Check Offender Records needs a persistent link between an authenticated
    biometric template and its juvenile profile. Run this once against the
    JuvenileContext database before using the template lookup in the module.
    Existing juvenile rows remain unlinked until their template IDs are enrolled.
*/
IF COL_LENGTH('dbo.juveniles', 'biometric_template_id') IS NULL
BEGIN
    ALTER TABLE dbo.juveniles
        ADD biometric_template_id NVARCHAR(100) NULL;
END;
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = 'IX_juveniles_biometric_template_id'
      AND object_id = OBJECT_ID('dbo.juveniles')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_juveniles_biometric_template_id
        ON dbo.juveniles (biometric_template_id);
END;
GO
