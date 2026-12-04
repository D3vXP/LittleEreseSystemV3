/* =====================================================================
   Migration_17_FullPaidPackageCommission.sql

   Whole Package commission rule:
     - A package commission is released only after the package's charged
       bill is fully paid.
     - The commission is based on the FULL net package amount, not
       package price / number of sessions.
     - Only ONE commission exists for the whole package. Later sessions
       do not create additional commission rows.
     - Per Session services are not changed.

   Existing data repair is deliberately conservative: only packages whose
   related commission rows are ALL still Unpaid are consolidated/repriced.
   Already-paid payout history is never rewritten.
   ===================================================================== */
SET XACT_ABORT ON;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.extended_properties
    WHERE class = 0
      AND name = N'LittleErese_FullPaidPackageCommission_v1'
)
BEGIN
    BEGIN TRY
        BEGIN TRANSACTION;

        IF OBJECT_ID('tempdb..#EligiblePackages') IS NOT NULL DROP TABLE #EligiblePackages;
        IF OBJECT_ID('tempdb..#PackageKeepers') IS NOT NULL DROP TABLE #PackageKeepers;

        /* Whole-package records that have commission rows, but none has been paid out yet. */
        SELECT DISTINCT package_line.package_id
        INTO #EligiblePackages
        FROM dbo.Commissions c
        INNER JOIN dbo.AppointmentServices package_line
                ON package_line.appointment_service_id = c.appointment_service_id
        INNER JOIN dbo.Services s ON s.service_id = package_line.service_id
        WHERE package_line.package_id IS NOT NULL
          AND s.pricing_mode = 'Whole Package'
          AND NOT EXISTS
          (
              SELECT 1
              FROM dbo.Commissions paid_c
              INNER JOIN dbo.AppointmentServices paid_line
                      ON paid_line.appointment_service_id = paid_c.appointment_service_id
              WHERE paid_line.package_id = package_line.package_id
                AND paid_c.payout_status = 'Paid'
          );

        /* Keep the earliest unpaid commission row as the one package commission. */
        SELECT e.package_id, MIN(c.commission_id) AS keeper_commission_id
        INTO #PackageKeepers
        FROM #EligiblePackages e
        INNER JOIN dbo.AppointmentServices package_line
                ON package_line.package_id = e.package_id
        INNER JOIN dbo.Commissions c
                ON c.appointment_service_id = package_line.appointment_service_id
        GROUP BY e.package_id;

        /* Reprice the keeper to the full NET package amount, but only when the
           original charged package bill has actually been paid in full. */
        UPDATE keeper
        SET keeper.commission_amount = ROUND(
                CASE
                    WHEN charge.subtotal > 0 AND charge.discount_amount > 0
                    THEN charge.line_amount - (charge.discount_amount * (charge.line_amount / charge.subtotal))
                    ELSE charge.line_amount
                END * keeper.commission_rate / 100.0, 2),
            keeper.payment_id = CASE WHEN charge.last_payment_id > 0 THEN charge.last_payment_id ELSE keeper.payment_id END
        FROM dbo.Commissions keeper
        INNER JOIN #PackageKeepers k ON k.keeper_commission_id = keeper.commission_id
        CROSS APPLY
        (
            SELECT TOP 1
                   charged.price * ISNULL(NULLIF(charged.quantity, 0), 1) AS line_amount,
                   b.subtotal,
                   b.discount_amount,
                   b.balance_due,
                   b.payment_status,
                   ISNULL(last_payment.payment_id, 0) AS last_payment_id
            FROM dbo.AppointmentServices charged
            INNER JOIN dbo.Appointments a ON a.appointment_id = charged.appointment_id
            INNER JOIN dbo.Billing b ON b.appointment_id = a.appointment_id
            OUTER APPLY
            (
                SELECT TOP 1 p.payment_id
                FROM dbo.Payments p
                WHERE p.billing_id = b.billing_id
                  AND p.verification_status <> 'Rejected'
                ORDER BY p.payment_date DESC, p.payment_id DESC
            ) last_payment
            WHERE charged.package_id = k.package_id
              AND charged.status <> 'Cancelled'
              AND charged.price > 0
            ORDER BY charged.appointment_service_id
        ) charge
        WHERE charge.balance_due <= 0
          AND charge.payment_status = 'Paid';

        /* If old code already created split unpaid commissions on several sessions,
           remove the extras after the fully-paid package keeper has been corrected. */
        DELETE extra
        FROM dbo.Commissions extra
        INNER JOIN dbo.AppointmentServices extra_line
                ON extra_line.appointment_service_id = extra.appointment_service_id
        INNER JOIN #PackageKeepers k
                ON k.package_id = extra_line.package_id
        CROSS APPLY
        (
            SELECT TOP 1 b.balance_due, b.payment_status
            FROM dbo.AppointmentServices charged
            INNER JOIN dbo.Appointments a ON a.appointment_id = charged.appointment_id
            INNER JOIN dbo.Billing b ON b.appointment_id = a.appointment_id
            WHERE charged.package_id = k.package_id
              AND charged.status <> 'Cancelled'
              AND charged.price > 0
            ORDER BY charged.appointment_service_id
        ) charge
        WHERE extra.commission_id <> k.keeper_commission_id
          AND extra.payout_status = 'Unpaid'
          AND charge.balance_due <= 0
          AND charge.payment_status = 'Paid';

        EXEC sys.sp_addextendedproperty
            @name = N'LittleErese_FullPaidPackageCommission_v1',
            @value = N'Completed';

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END;
GO
