using System.Data.Entity;

namespace Juvenile_Record_System.Models
{
    public class JuvenileContext : DbContext
    {
        private static readonly object SchemaLock = new object();
        private static bool _schemaReady;

        static JuvenileContext()
        {
            Database.SetInitializer<JuvenileContext>(null);
        }

        public JuvenileContext() : base("name=JuvenileContext")
        {
            EnsureSchema();
        }

        private void EnsureSchema()
        {
            if (_schemaReady) return;

            lock (SchemaLock)
            {
                if (_schemaReady) return;

                Database.ExecuteSqlCommand(
                    TransactionalBehavior.DoNotEnsureTransaction,
                    EnsureBiometricTemplateColumnSql);

                _schemaReady = true;
            }
        }

        private const string EnsureBiometricTemplateColumnSql = @"
IF COL_LENGTH(N'dbo.juveniles', N'biometric_template_id') IS NULL
BEGIN
    ALTER TABLE dbo.juveniles
        ADD biometric_template_id NVARCHAR(100) NULL;
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = N'IX_juveniles_biometric_template_id'
      AND object_id = OBJECT_ID(N'dbo.juveniles')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_juveniles_biometric_template_id
        ON dbo.juveniles (biometric_template_id);
END;";

        public DbSet<Juvenile> Juveniles { get; set; }
        public DbSet<Guardian> Guardians { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<Role> Roles { get; set; }
        public DbSet<Violation> Violations { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }
    }
}