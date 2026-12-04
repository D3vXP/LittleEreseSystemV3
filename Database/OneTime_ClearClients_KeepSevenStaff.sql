/* CAPSTONE CLIENT CLEAN START — MANUAL OPERATION ONLY.
   Database: LittleEresesDB. FIRST: stop the app and back up the database.
   PREVIEW mode: @ConfirmClientReset=0.  To execute set it to 1.
   Deletes ALL clients and linked visits, appointments, payments, commissions,
   and their activity log. Does not delete administrators, service catalog,
   promotions, rooms, or maintenance configuration.
   This permanently removes financial histories; use only for capstone reset.
   First launch the updated application to create the staff roster with Migration_28.
   This reset also removes extra NON-ADMIN staff accounts outside the paper roster.
*/
USE [LittleEresesDB];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
DECLARE @ConfirmClientReset BIT = 0; /* change to 1 AFTER backup */
SELECT 'Clients' AS record_type, COUNT(*) AS records FROM dbo.Clients
UNION ALL SELECT 'Appointments',COUNT(*) FROM dbo.Appointments
UNION ALL SELECT 'InstantServiceVisits',COUNT(*) FROM dbo.InstantServiceVisits
UNION ALL SELECT 'Payments',COUNT(*) FROM dbo.Payments
UNION ALL SELECT 'Staff',COUNT(*) FROM dbo.Users WHERE role='Staff';
IF @ConfirmClientReset<>1
BEGIN
    PRINT 'PREVIEW MODE: no changes. Back up DB and set @ConfirmClientReset=1.';
    RETURN;
END;
IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE role='Admin' AND status='Active' AND can_login=1)
    THROW 51220,'No active administrator. Nothing deleted.',1;
IF NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE class=0
              AND name=N'LEAS_PaperRoster_SevenStaff_20261202')
    THROW 51221,'Launch updated application once to provision seven staff before cleanup.',1;
IF EXISTS(SELECT 1 FROM sys.extended_properties WHERE class=0
          AND name=N'LEAS_AllClientsClean_20261202')
BEGIN
    PRINT 'Client reset already performed once; no changes.';
    RETURN;
END;
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID('dbo.InstantVisitEvents','U') IS NOT NULL DELETE FROM dbo.InstantVisitEvents;
    IF OBJECT_ID('dbo.InstantServiceVisits','U') IS NOT NULL DELETE FROM dbo.InstantServiceVisits;
    IF OBJECT_ID('dbo.ClientServiceScreenings','U') IS NOT NULL DELETE FROM dbo.ClientServiceScreenings;
    IF OBJECT_ID('dbo.AppointmentAttendance','U') IS NOT NULL DELETE FROM dbo.AppointmentAttendance;
    IF OBJECT_ID('dbo.ServiceRescheduleHistory','U') IS NOT NULL DELETE FROM dbo.ServiceRescheduleHistory;
    IF OBJECT_ID('dbo.PaymentReviews','U') IS NOT NULL DELETE FROM dbo.PaymentReviews;
    DELETE FROM dbo.Commissions;
    DELETE FROM dbo.Payments;
    DELETE FROM dbo.Billing;
    DELETE FROM dbo.AppointmentRooms;
    DELETE FROM dbo.AppointmentStaff;
    DELETE FROM dbo.AppointmentHistory;
    DELETE FROM dbo.AppointmentServices;
    DELETE FROM dbo.Appointments;
    DELETE FROM dbo.ClientPackages;
    DELETE FROM dbo.Clients;
    /* Clean up old client names from free-text audit logs. */
    DELETE FROM dbo.ActivityLog;

    /* Keep precisely the seven expected staff (and all administrator profiles).
       AccountRecovery and StaffSpecialties are dependent on staff identities. */
    IF OBJECT_ID('dbo.AccountRecovery','U') IS NOT NULL
        DELETE a FROM dbo.AccountRecovery a JOIN dbo.Users u ON u.user_id=a.user_id
        WHERE u.role='Staff' AND LOWER(u.username) NOT IN
          ('aesthetician1','aesthetician2','aesthetician3','aesthetician4','massage1','massage2','nurse');
    DELETE ss FROM dbo.StaffSpecialties ss INNER JOIN dbo.Users u ON ss.user_id=u.user_id
        WHERE u.role='Staff' AND LOWER(u.username) NOT IN
          ('aesthetician1','aesthetician2','aesthetician3','aesthetician4','massage1','massage2','nurse');
    DELETE FROM dbo.Users WHERE role='Staff' AND LOWER(username) NOT IN
          ('aesthetician1','aesthetician2','aesthetician3','aesthetician4','massage1','massage2','nurse');

    IF EXISTS(SELECT 1 FROM dbo.Clients) OR EXISTS(SELECT 1 FROM dbo.Appointments)
       OR EXISTS(SELECT 1 FROM dbo.InstantServiceVisits) OR EXISTS(SELECT 1 FROM dbo.Payments)
       THROW 51222,'Client/transaction cleanup failed; all changes rolled back.',1;
    IF (SELECT COUNT(*) FROM dbo.Users WHERE role='Staff')<>7
       THROW 51223,'Staff roster is not exactly seven; all changes rolled back.',1;
    IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE role='Admin' AND status='Active' AND can_login=1)
       THROW 51224,'Administrator check failed; all changes rolled back.',1;
    EXEC sys.sp_addextendedproperty @name=N'LEAS_AllClientsClean_20261202',
      @value=N'Client data and linked transactions reset once for capstone';
    COMMIT TRANSACTION;
    PRINT 'SUCCESS: 0 clients, 0 appointments, 0 walk-in visits, 0 payments; 7 staff + administrator(s).';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
SELECT 'Clients' AS record_type,COUNT(*) AS records FROM dbo.Clients
UNION ALL SELECT 'Appointments',COUNT(*) FROM dbo.Appointments
UNION ALL SELECT 'InstantServiceVisits',COUNT(*) FROM dbo.InstantServiceVisits
UNION ALL SELECT 'Payments',COUNT(*) FROM dbo.Payments
UNION ALL SELECT 'Staff',COUNT(*) FROM dbo.Users WHERE role='Staff'
UNION ALL SELECT 'Admins',COUNT(*) FROM dbo.Users WHERE role='Admin';
