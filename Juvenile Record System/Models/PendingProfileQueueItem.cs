using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Entity;
using System.Linq;

namespace Juvenile_Record_System.Models
{
    [Table("pending_profile_queue")]
    public class PendingProfileQueueItem
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Column("queue_id")]
        public int QueueId { get; set; }

        [Required]
        [StringLength(50)]
        [Column("biometric_code")]
        public string BiometricCode { get; set; }

        [Required]
        [StringLength(20)]
        [Column("mode")]
        public string Mode { get; set; } // "create" or "update"

        [Column("juvenile_id")]
        public int? JuvenileId { get; set; }

        [StringLength(100)]
        [Column("full_name")]
        public string FullName { get; set; }

        [Column("birth_date", TypeName = "date")]
        public DateTime? BirthDate { get; set; }

        [Required]
        [StringLength(20)]
        [Column("status")]
        public string Status { get; set; } = "Pending"; // "Pending", "Completed"

        [Column("queued_by")]
        public int? QueuedBy { get; set; }

        [Column("queued_at")]
        public DateTime QueuedAt { get; set; } = DateTime.Now;

        [Column("processed_at")]
        public DateTime? ProcessedAt { get; set; }
    }

    public static class PendingProfileQueueStore
    {
        public static void EnsureTable(DbContext context)
        {
            context.Database.ExecuteSqlCommand(@"
                IF OBJECT_ID(N'dbo.pending_profile_queue', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.pending_profile_queue (
                        queue_id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        biometric_code NVARCHAR(50) NOT NULL,
                        mode NVARCHAR(20) NOT NULL,
                        juvenile_id INT NULL,
                        full_name NVARCHAR(100) NULL,
                        birth_date DATE NULL,
                        status NVARCHAR(20) NOT NULL DEFAULT N'Pending',
                        queued_by INT NULL,
                        queued_at DATETIME NOT NULL DEFAULT GETDATE(),
                        processed_at DATETIME NULL
                    );
                END");
        }

        public static int EnqueuePending(
            string biometricCode,
            string mode,
            int? juvenileId,
            string fullName,
            DateTime? birthDate,
            int? queuedBy)
        {
            using (var bioDb = new BiometricsContext())
            {
                bioDb.EnsureTable();
                EnsureTable(bioDb);

                string code = (biometricCode ?? string.Empty).Trim();
                string normalizedMode = string.Equals(mode, "update", StringComparison.OrdinalIgnoreCase) ? "update" : "create";

                var existingPending = bioDb.Database.SqlQuery<PendingProfileQueueItem>(
                    @"SELECT TOP 1
                        queue_id AS QueueId,
                        biometric_code AS BiometricCode,
                        mode AS Mode,
                        juvenile_id AS JuvenileId,
                        full_name AS FullName,
                        birth_date AS BirthDate,
                        status AS Status,
                        queued_by AS QueuedBy,
                        queued_at AS QueuedAt,
                        processed_at AS ProcessedAt
                      FROM dbo.pending_profile_queue
                      WHERE biometric_code = @p0 AND status = N'Pending'
                      ORDER BY queue_id DESC", code).FirstOrDefault();

                if (existingPending != null)
                {
                    bioDb.Database.ExecuteSqlCommand(
                        @"UPDATE dbo.pending_profile_queue
                          SET mode = @p0,
                              juvenile_id = @p1,
                              full_name = @p2,
                              birth_date = @p3,
                              queued_by = @p4,
                              queued_at = GETDATE()
                          WHERE queue_id = @p5",
                        normalizedMode,
                        (object)juvenileId ?? DBNull.Value,
                        (object)fullName ?? DBNull.Value,
                        (object)(birthDate?.Date) ?? DBNull.Value,
                        (object)queuedBy ?? DBNull.Value,
                        existingPending.QueueId);

                    return existingPending.QueueId;
                }

                return bioDb.Database.SqlQuery<int>(
                    @"INSERT INTO dbo.pending_profile_queue
                        (biometric_code, mode, juvenile_id, full_name, birth_date, status, queued_by, queued_at)
                      VALUES
                        (@p0, @p1, @p2, @p3, @p4, N'Pending', @p5, GETDATE());
                      SELECT CAST(SCOPE_IDENTITY() AS INT);",
                    code,
                    normalizedMode,
                    (object)juvenileId ?? DBNull.Value,
                    (object)fullName ?? DBNull.Value,
                    (object)(birthDate?.Date) ?? DBNull.Value,
                    (object)queuedBy ?? DBNull.Value).First();
            }
        }

        public static List<PendingProfileQueueItem> GetPendingItems()
        {
            using (var bioDb = new BiometricsContext())
            {
                bioDb.EnsureTable();
                EnsureTable(bioDb);

                return bioDb.Database.SqlQuery<PendingProfileQueueItem>(
                    @"SELECT
                        queue_id AS QueueId,
                        biometric_code AS BiometricCode,
                        mode AS Mode,
                        juvenile_id AS JuvenileId,
                        full_name AS FullName,
                        birth_date AS BirthDate,
                        status AS Status,
                        queued_by AS QueuedBy,
                        queued_at AS QueuedAt,
                        processed_at AS ProcessedAt
                      FROM dbo.pending_profile_queue
                      WHERE status = N'Pending'
                      ORDER BY queued_at DESC, queue_id DESC").ToList();
            }
        }

        public static PendingProfileQueueItem GetById(int queueId)
        {
            using (var bioDb = new BiometricsContext())
            {
                bioDb.EnsureTable();
                EnsureTable(bioDb);

                return bioDb.Database.SqlQuery<PendingProfileQueueItem>(
                    @"SELECT TOP 1
                        queue_id AS QueueId,
                        biometric_code AS BiometricCode,
                        mode AS Mode,
                        juvenile_id AS JuvenileId,
                        full_name AS FullName,
                        birth_date AS BirthDate,
                        status AS Status,
                        queued_by AS QueuedBy,
                        queued_at AS QueuedAt,
                        processed_at AS ProcessedAt
                      FROM dbo.pending_profile_queue
                      WHERE queue_id = @p0", queueId).FirstOrDefault();
            }
        }

        public static void MarkCompleted(int? queueId, string biometricCode)
        {
            using (var bioDb = new BiometricsContext())
            {
                bioDb.EnsureTable();
                EnsureTable(bioDb);

                if (queueId.HasValue && queueId.Value > 0)
                {
                    bioDb.Database.ExecuteSqlCommand(
                        @"UPDATE dbo.pending_profile_queue
                          SET status = N'Completed', processed_at = GETDATE()
                          WHERE queue_id = @p0 AND status = N'Pending'", queueId.Value);
                }
                else if (!string.IsNullOrWhiteSpace(biometricCode))
                {
                    bioDb.Database.ExecuteSqlCommand(
                        @"UPDATE dbo.pending_profile_queue
                          SET status = N'Completed', processed_at = GETDATE()
                          WHERE biometric_code = @p0 AND status = N'Pending'", biometricCode.Trim());
                }
            }
        }
    }
}