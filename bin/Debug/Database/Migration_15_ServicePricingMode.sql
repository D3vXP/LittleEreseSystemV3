/* =====================================================================
   Migration_15_ServicePricingMode.sql
   Adds configurable pricing for multi-session services.

   Per Session    - every appointment/session carries the service price.
   Whole Package  - Session 1 carries the package price; later sessions are 0.

   Existing multi-session services keep the legacy Whole Package behavior.
   PRP/Vampire Facial is corrected to Per Session based on the capstone's
   documented price of 3000 per session.
   ===================================================================== */

IF COL_LENGTH('Services', 'pricing_mode') IS NULL
    ALTER TABLE Services ADD pricing_mode VARCHAR(20) NOT NULL
        CONSTRAINT DF_Services_PricingMode DEFAULT 'Per Session';
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.extended_properties
    WHERE class = 0
      AND name = N'LittleErese_ServicePricingMode_v1'
)
BEGIN
    /* Preserve the old package-price behavior for existing multi-session services. */
    UPDATE Services
    SET pricing_mode = CASE WHEN default_total_sessions > 1 THEN 'Whole Package' ELSE 'Per Session' END;

    /* PRP/Vampire Facial is priced per treatment session. */
    UPDATE Services
    SET pricing_mode = 'Per Session'
    WHERE service_name IN ('PRP/Vampire Facial', 'PRP Vampire Facial', 'PRP Vampire Facial (EXAMPLE)');

    /* Repair already-created UPCOMING PRP follow-up sessions that were saved as free. */
    UPDATE asv
    SET asv.price = s.price
    FROM AppointmentServices asv
    INNER JOIN Appointments a ON a.appointment_id = asv.appointment_id
    INNER JOIN Services s ON s.service_id = asv.service_id
    INNER JOIN Billing b ON b.appointment_id = a.appointment_id
    WHERE a.status = 'Upcoming'
      AND asv.status <> 'Cancelled'
      AND ISNULL(asv.total_sessions, 1) > 1
      AND ISNULL(asv.session_number, 1) > 1
      AND s.pricing_mode = 'Per Session'
      AND asv.price = 0
      AND b.total_amount = 0;

    /* Rebuild only those zero-value future bills. No collected payment is changed. */
    ;WITH FutureBillTotals AS
    (
        SELECT b.billing_id,
               SUM(asv.price * ISNULL(NULLIF(asv.quantity, 0), 1)) AS new_total
        FROM Billing b
        INNER JOIN Appointments a ON a.appointment_id = b.appointment_id
        INNER JOIN AppointmentServices asv ON asv.appointment_id = a.appointment_id
        INNER JOIN Services s ON s.service_id = asv.service_id
        WHERE a.status = 'Upcoming'
          AND asv.status <> 'Cancelled'
          AND ISNULL(asv.total_sessions, 1) > 1
          AND ISNULL(asv.session_number, 1) > 1
          AND s.pricing_mode = 'Per Session'
          AND b.total_amount = 0
        GROUP BY b.billing_id
    )
    UPDATE b
    SET b.subtotal = f.new_total,
        b.discount_amount = 0,
        b.total_amount = f.new_total,
        b.balance_due = f.new_total,
        b.downpayment = 0,
        b.downpayment_status = 'None',
        b.payment_status = CASE WHEN f.new_total > 0 THEN 'Unpaid' ELSE 'Paid' END,
        b.updated_at = GETDATE()
    FROM Billing b
    INNER JOIN FutureBillTotals f ON f.billing_id = b.billing_id;

    EXEC sys.sp_addextendedproperty
        @name = N'LittleErese_ServicePricingMode_v1',
        @value = N'Completed';
END;
GO
