/* Migration 20 - Client-selected weekly sessions and payment-plan metadata.
   Every catalog Service now represents ONE session at its listed price.
   When a client requests more than one session, the booking creates a client plan and
   weekly follow-up appointments at the same time. */

IF COL_LENGTH('ClientPackages', 'unit_price') IS NULL
BEGIN
    ALTER TABLE ClientPackages ADD unit_price DECIMAL(10,2) NULL;
END
GO

IF COL_LENGTH('ClientPackages', 'plan_total_amount') IS NULL
BEGIN
    ALTER TABLE ClientPackages ADD plan_total_amount DECIMAL(10,2) NULL;
END
GO

/* Preserve useful snapshots for existing plans where possible. */
UPDATE cp
SET unit_price = ISNULL(cp.unit_price, s.price),
    plan_total_amount = ISNULL(cp.plan_total_amount, s.price * cp.total_sessions)
FROM ClientPackages cp
INNER JOIN Services s ON s.service_id = cp.service_id
WHERE cp.unit_price IS NULL OR cp.plan_total_amount IS NULL;
GO

/* The service master no longer dictates package/session counts or medical intervals.
   The price is always the price of one visit. Session count is chosen at booking time. */
UPDATE Services
SET default_total_sessions = 1,
    pricing_mode = 'Per Session',
    schedule_type = 'Single',
    interval_value = NULL,
    interval_unit = NULL,
    min_interval_value = NULL,
    max_interval_value = NULL;
GO
