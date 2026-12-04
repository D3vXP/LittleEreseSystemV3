-- Add a shared identifier for the 1-3 service lines in a single instant visit.
-- Idempotent: do not alter or delete existing instant-service data.
-- Dynamic SQL and separate GO batches avoid SQL Server error 207: a reference
-- to a column added earlier in the same compilation batch.
IF OBJECT_ID(N'dbo.InstantServiceVisits', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.InstantServiceVisits', N'batch_id') IS NULL
BEGIN
    EXEC(N'ALTER TABLE dbo.InstantServiceVisits ADD batch_id uniqueidentifier NULL;');
END;
GO

IF OBJECT_ID(N'dbo.InstantServiceVisits', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.InstantServiceVisits', N'batch_id') IS NOT NULL
   AND NOT EXISTS
   (
       SELECT 1
       FROM sys.indexes
       WHERE object_id = OBJECT_ID(N'dbo.InstantServiceVisits')
         AND name = N'IX_InstantServiceVisits_Batch'
   )
BEGIN
    EXEC(N'CREATE NONCLUSTERED INDEX IX_InstantServiceVisits_Batch
           ON dbo.InstantServiceVisits(batch_id)
           WHERE batch_id IS NOT NULL;');
END;
GO
