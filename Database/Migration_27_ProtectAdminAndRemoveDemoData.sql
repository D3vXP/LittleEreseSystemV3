/* Capstone final clean demo migration.
   Back up the existing LocalDB before upgrading. This intentionally removes only
   previously seeded fictional identities with exact known names/contact numbers.
   Customer records entered by staff are preserved; demo staff who have business/audit
   history are deactivated instead of erased. The service catalog is untouched.
*/
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties
               WHERE class = 0 AND name = N'LEAS_DemoCleanup_20261120')
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRY
        BEGIN TRANSACTION;

        CREATE TABLE #SampleClients (client_id INT NOT NULL PRIMARY KEY);
        INSERT INTO #SampleClients(client_id)
        SELECT c.client_id
        FROM dbo.Clients AS c
        WHERE
            (c.first_name LIKE 'Sample %' AND c.contact_number BETWEEN '09171234501' AND '09171234512')
            OR (c.first_name='Sample Eliza' AND c.last_name='Testclient' AND c.contact_number='09179990001')
            OR (c.first_name='Sample Nico' AND c.last_name='Democlient' AND c.contact_number='09179990002')
            OR (c.first_name='Sample Mara' AND c.last_name='Trainingclient' AND c.contact_number='09179990003')
            OR (c.first_name='Ava' AND c.last_name='Cruz' AND c.contact_number='09981110001'
                AND c.address='Sample Process Address 1')
            OR (c.first_name='Bianca' AND c.last_name='Santos' AND c.contact_number='09981110002'
                AND c.address='Sample Process Address 2')
            OR (c.first_name='Carla' AND c.last_name='Reyes' AND c.contact_number='09981110003'
                AND c.address='Sample Process Address 3');

        CREATE TABLE #SampleAppointments (appointment_id INT NOT NULL PRIMARY KEY);
        INSERT INTO #SampleAppointments
            SELECT a.appointment_id FROM dbo.Appointments AS a
            WHERE a.client_id IN (SELECT client_id FROM #SampleClients);

        CREATE TABLE #SampleBilling (billing_id INT NOT NULL PRIMARY KEY);
        INSERT INTO #SampleBilling
            SELECT b.billing_id FROM dbo.Billing AS b
            WHERE b.appointment_id IN (SELECT appointment_id FROM #SampleAppointments);

        IF OBJECT_ID(N'dbo.InstantVisitEvents',N'U') IS NOT NULL
            DELETE e FROM dbo.InstantVisitEvents AS e
            INNER JOIN dbo.InstantServiceVisits AS v ON v.visit_id=e.visit_id
            WHERE v.client_id IN (SELECT client_id FROM #SampleClients);
        IF OBJECT_ID(N'dbo.InstantServiceVisits',N'U') IS NOT NULL
            DELETE FROM dbo.InstantServiceVisits
            WHERE client_id IN (SELECT client_id FROM #SampleClients);
        IF OBJECT_ID(N'dbo.ClientServiceScreenings',N'U') IS NOT NULL
            DELETE FROM dbo.ClientServiceScreenings
            WHERE client_id IN (SELECT client_id FROM #SampleClients);
        IF OBJECT_ID(N'dbo.AppointmentAttendance',N'U') IS NOT NULL
            DELETE FROM dbo.AppointmentAttendance
            WHERE appointment_id IN (SELECT appointment_id FROM #SampleAppointments);
        IF OBJECT_ID(N'dbo.ServiceRescheduleHistory',N'U') IS NOT NULL
            DELETE FROM dbo.ServiceRescheduleHistory
            WHERE appointment_service_id IN
              (SELECT x.appointment_service_id FROM dbo.AppointmentServices x
               WHERE x.appointment_id IN (SELECT appointment_id FROM #SampleAppointments));
        IF OBJECT_ID(N'dbo.PaymentReviews',N'U') IS NOT NULL
            DELETE FROM dbo.PaymentReviews
            WHERE payment_id IN
              (SELECT p.payment_id FROM dbo.Payments p
               WHERE p.billing_id IN (SELECT billing_id FROM #SampleBilling));

        DELETE FROM dbo.Commissions
        WHERE appointment_service_id IN
              (SELECT x.appointment_service_id FROM dbo.AppointmentServices x
               WHERE x.appointment_id IN (SELECT appointment_id FROM #SampleAppointments))
           OR payment_id IN
              (SELECT p.payment_id FROM dbo.Payments p
               WHERE p.billing_id IN (SELECT billing_id FROM #SampleBilling));
        DELETE FROM dbo.Payments WHERE billing_id IN (SELECT billing_id FROM #SampleBilling);
        DELETE FROM dbo.Billing WHERE billing_id IN (SELECT billing_id FROM #SampleBilling);
        DELETE FROM dbo.AppointmentRooms WHERE appointment_id IN (SELECT appointment_id FROM #SampleAppointments);
        DELETE FROM dbo.AppointmentStaff WHERE appointment_id IN (SELECT appointment_id FROM #SampleAppointments);
        DELETE FROM dbo.AppointmentHistory WHERE appointment_id IN (SELECT appointment_id FROM #SampleAppointments);
        DELETE FROM dbo.AppointmentServices WHERE appointment_id IN (SELECT appointment_id FROM #SampleAppointments);
        DELETE FROM dbo.Appointments WHERE appointment_id IN (SELECT appointment_id FROM #SampleAppointments);
        DELETE FROM dbo.ClientPackages WHERE client_id IN (SELECT client_id FROM #SampleClients);
        DELETE FROM dbo.Clients WHERE client_id IN (SELECT client_id FROM #SampleClients);

        /* Remove the unused default staff profiles when no audit or operational record
           refers to them. Preserve any staff account created or edited by a user. */
        CREATE TABLE #UnusedDemoStaff (user_id INT NOT NULL PRIMARY KEY);
        INSERT INTO #UnusedDemoStaff(user_id)
        SELECT u.user_id FROM dbo.Users u
        WHERE u.role='Staff'
          AND ((u.username='aesthetician2' AND u.full_name='Aesthetician 2')
            OR (u.username='aesthetician3' AND u.full_name='Aesthetician 3')
            OR (u.username='aesthetician4' AND u.full_name='Aesthetician 4')
            OR (u.username='massage1' AND u.full_name='Massage Therapist 1')
            OR (u.username='massage2' AND u.full_name='Massage Therapist 2')
            OR (u.username='nurse' AND u.full_name='Nurse')
            OR (u.username='frontdesk' AND u.full_name='Front Desk'));

        /* Referenced identities remain for audit, but cannot log in or take assignments. */
        UPDATE dbo.Users SET status='Inactive'
        WHERE user_id IN (SELECT user_id FROM #UnusedDemoStaff);

        DELETE FROM dbo.AccountRecovery
        WHERE user_id IN (SELECT user_id FROM #UnusedDemoStaff);

        DELETE FROM dbo.StaffSpecialties
        WHERE user_id IN (SELECT user_id FROM #UnusedDemoStaff);

        DELETE u FROM dbo.Users u
        WHERE u.user_id IN (SELECT user_id FROM #UnusedDemoStaff)
          AND NOT EXISTS (SELECT 1 FROM dbo.ActivityLog a WHERE a.user_id=u.user_id)
          AND NOT EXISTS (SELECT 1 FROM dbo.Appointments a WHERE a.user_id=u.user_id)
          AND NOT EXISTS (SELECT 1 FROM dbo.AppointmentStaff x WHERE x.user_id=u.user_id)
          AND NOT EXISTS (SELECT 1 FROM dbo.AppointmentHistory x WHERE x.changed_by=u.user_id)
          AND NOT EXISTS (SELECT 1 FROM dbo.Payments p WHERE p.received_by=u.user_id)
          AND NOT EXISTS (SELECT 1 FROM dbo.Commissions c WHERE c.user_id=u.user_id)
          AND NOT EXISTS (SELECT 1 FROM dbo.ServiceRescheduleHistory x WHERE x.authorized_by=u.user_id)
          AND NOT EXISTS (SELECT 1 FROM dbo.ClientServiceScreenings s WHERE s.requested_by=u.user_id OR s.reviewed_by=u.user_id)
          AND NOT EXISTS (SELECT 1 FROM dbo.InstantServiceVisits v WHERE v.technician_id=u.user_id
                             OR v.assistant_nurse_id=u.user_id OR v.recorded_by=u.user_id OR v.verified_by=u.user_id)
          AND NOT EXISTS (SELECT 1 FROM dbo.InstantVisitEvents e WHERE e.user_id=u.user_id);

        /* Re-enable the administrator if a previous build left it disabled. */
        UPDATE dbo.Users SET status='Active',can_login=1 WHERE role='Admin';

        EXEC sys.sp_addextendedproperty
             @name=N'LEAS_DemoCleanup_20261120',
             @value=N'Completed';
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO

/* SQL-level defense: neither the UI nor direct SQL can delete, disable,
   or demote an administrator. Legitimate password/profile edits remain allowed. */
CREATE OR ALTER TRIGGER dbo.TR_Users_ProtectAdministrators
ON dbo.Users
AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS
    (
        SELECT 1 FROM deleted d
        WHERE d.role='Admin'
          AND (NOT EXISTS(SELECT 1 FROM inserted i WHERE i.user_id=d.user_id)
               OR EXISTS(SELECT 1 FROM inserted i
                         WHERE i.user_id=d.user_id AND
                           (i.role<>'Admin' OR i.status<>'Active' OR i.can_login<>1)))
    )
    OR EXISTS
    (
        SELECT 1 FROM inserted i
        WHERE i.role='Admin' AND (i.status<>'Active' OR i.can_login<>1)
    )
    BEGIN
        THROW 51027, 'Administrator accounts cannot be deleted, disabled, or demoted.', 1;
    END;
END;
GO
