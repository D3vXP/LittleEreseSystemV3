/*
   Client archiving support.
   Safe for both existing databases and fresh installs, and safe to run repeatedly.

   IMPORTANT: SQL Server compiles a whole batch before executing it.  The ADD COLUMN
   must therefore be in its own batch before later statements reference [status].
*/

IF OBJECT_ID('dbo.Clients', 'U') IS NOT NULL
   AND COL_LENGTH('dbo.Clients', 'status') IS NULL
BEGIN
    ALTER TABLE dbo.Clients ADD status VARCHAR(20) NULL;
END;
GO

/* Normalise existing rows before making the column required. */
IF OBJECT_ID('dbo.Clients', 'U') IS NOT NULL
   AND COL_LENGTH('dbo.Clients', 'status') IS NOT NULL
BEGIN
    UPDATE dbo.Clients
       SET status = 'Active'
     WHERE status IS NULL
        OR status NOT IN ('Active', 'Archived');

    IF EXISTS (
        SELECT 1
          FROM sys.columns
         WHERE object_id = OBJECT_ID('dbo.Clients')
           AND name = 'status'
           AND is_nullable = 1
    )
    BEGIN
        ALTER TABLE dbo.Clients ALTER COLUMN status VARCHAR(20) NOT NULL;
    END;
END;
GO

/* Add a default only when this column does not already have one (fresh installs do). */
IF OBJECT_ID('dbo.Clients', 'U') IS NOT NULL
   AND COL_LENGTH('dbo.Clients', 'status') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
         FROM sys.default_constraints dc
         INNER JOIN sys.columns c
                 ON c.object_id = dc.parent_object_id
                AND c.column_id = dc.parent_column_id
        WHERE dc.parent_object_id = OBJECT_ID('dbo.Clients')
          AND c.name = 'status'
   )
BEGIN
    ALTER TABLE dbo.Clients
        ADD CONSTRAINT DF_Clients_Status DEFAULT 'Active' FOR status;
END;
GO

/* Add the archive-status check only when it is not already present. */
IF OBJECT_ID('dbo.Clients', 'U') IS NOT NULL
   AND COL_LENGTH('dbo.Clients', 'status') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
         FROM sys.check_constraints
        WHERE parent_object_id = OBJECT_ID('dbo.Clients')
          AND name = 'CK_Clients_Status'
   )
BEGIN
    ALTER TABLE dbo.Clients WITH CHECK
        ADD CONSTRAINT CK_Clients_Status CHECK (status IN ('Active', 'Archived'));
END;
GO
