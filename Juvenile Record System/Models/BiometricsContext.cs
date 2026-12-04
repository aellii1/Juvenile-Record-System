using System.Data.Entity;

namespace Juvenile_Record_System.Models
{
    /// <summary>
    /// Database access for biometric captures. Uses the same database as JuvenileContext
    /// but is kept separate so the existing context and tables are not changed.
    /// The biometric_captures table is created automatically the first time it is needed
    /// (same SQL as App_Data/CreateBiometricCaptures.sql).
    /// </summary>
    public class BiometricsContext : DbContext
    {
        private static readonly object TableLock = new object();
        private static bool _tableReady;

        static BiometricsContext()
        {
            // Never let Entity Framework try to create or check the database schema.
            Database.SetInitializer<BiometricsContext>(null);
        }

        public BiometricsContext() : base("name=JuvenileContext")
        {
        }

        public DbSet<BiometricCapture> BiometricCaptures { get; set; }

        /// <summary>Creates the biometric_captures table if it does not exist yet.</summary>
        public void EnsureTable()
        {
            if (_tableReady) return;
            lock (TableLock)
            {
                if (_tableReady) return;
                Database.ExecuteSqlCommand(TransactionalBehavior.DoNotEnsureTransaction, CreateTableSql);
                _tableReady = true;
            }
        }

        private const string CreateTableSql = @"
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
END";
    }
}
