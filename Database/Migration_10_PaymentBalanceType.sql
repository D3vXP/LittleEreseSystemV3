/* Migration 10 - allow intermediate balance installments in Payments.payment_type.
   Idempotent: it only replaces the old check constraint when Balance is not already allowed.
   Compatible with SQL Server Express LocalDB. */
IF OBJECT_ID('dbo.Payments', 'U') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM sys.check_constraints cc
       WHERE cc.parent_object_id = OBJECT_ID('dbo.Payments')
         AND cc.definition LIKE '%payment_type%'
         AND cc.definition LIKE '%Balance%'
   )
BEGIN
    DECLARE @paymentTypeConstraint sysname;
    DECLARE @dropConstraintSql nvarchar(1000);

    SELECT TOP 1 @paymentTypeConstraint = cc.name
    FROM sys.check_constraints cc
    WHERE cc.parent_object_id = OBJECT_ID('dbo.Payments')
      AND cc.definition LIKE '%payment_type%';

    IF @paymentTypeConstraint IS NOT NULL
    BEGIN
        SET @dropConstraintSql =
            N'ALTER TABLE dbo.Payments DROP CONSTRAINT ' + QUOTENAME(@paymentTypeConstraint) + N';';
        EXEC sys.sp_executesql @dropConstraintSql;
    END;

    ALTER TABLE dbo.Payments WITH CHECK
        ADD CONSTRAINT CK_Payments_PaymentType
        CHECK (payment_type IN ('Downpayment', 'Balance', 'Final'));
END;
