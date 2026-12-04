/* Migration 19 - Service-level No Show.
   One appointment may contain services at different times. Missing one service must not
   close the client's other services. The retained reservation payment is tracked per line. */

IF COL_LENGTH('AppointmentServices', 'forfeited_amount') IS NULL
BEGIN
    ALTER TABLE AppointmentServices ADD forfeited_amount DECIMAL(10,2) NOT NULL
        CONSTRAINT DF_AppointmentServices_ForfeitedAmount DEFAULT (0);
END
GO

/* Migration 18 could have closed an entire multi-service appointment as No Show.
   Do not guess which individual service was actually missed, so existing records are left
   unchanged. New no-show actions are service-level from this migration onward. */
