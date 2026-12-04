/* Migration 18 - Explicit appointment outcome / No Show workflow.
   Time passing never completes a treatment. A no-show closes the bill while retaining
   verified payment as a non-refundable no-show fee and generates no commission. */

IF COL_LENGTH('Billing', 'forfeited_amount') IS NULL
BEGIN
    ALTER TABLE Billing ADD forfeited_amount DECIMAL(10,2) NOT NULL
        CONSTRAINT DF_Billing_ForfeitedAmount DEFAULT (0);
END
GO

DECLARE @apptConstraint sysname;
SELECT TOP 1 @apptConstraint = cc.name
FROM sys.check_constraints cc
WHERE cc.parent_object_id = OBJECT_ID('Appointments')
  AND cc.definition LIKE '%status%';
IF @apptConstraint IS NOT NULL
    EXEC('ALTER TABLE Appointments DROP CONSTRAINT [' + @apptConstraint + ']');
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_Appointments_Status_v18')
BEGIN
    ALTER TABLE Appointments ADD CONSTRAINT CK_Appointments_Status_v18
        CHECK (status IN ('Upcoming','Ongoing','Completed','Cancelled','Rescheduled','No Show'));
END
GO

DECLARE @serviceConstraint sysname;
SELECT TOP 1 @serviceConstraint = cc.name
FROM sys.check_constraints cc
WHERE cc.parent_object_id = OBJECT_ID('AppointmentServices')
  AND cc.definition LIKE '%status%';
IF @serviceConstraint IS NOT NULL
    EXEC('ALTER TABLE AppointmentServices DROP CONSTRAINT [' + @serviceConstraint + ']');
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_AppointmentServices_Status_v18')
BEGIN
    ALTER TABLE AppointmentServices ADD CONSTRAINT CK_AppointmentServices_Status_v18
        CHECK (status IN ('Pending','Completed','Cancelled','No Show'));
END
GO
