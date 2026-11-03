/* =====================================================================
   Migration_14_ConfigurableServiceIntervals.sql
   Adds configurable scheduling rules for multi-session services.

   Single   - one visit; no interval is used.
   Fixed    - future sessions use the same configured interval.
   Flexible - future sessions are initially scheduled at the recommended
              interval while min/max stores the scheduling guidance window.

   The initial defaults below run only once. After that, administrators may
   edit the schedule in Service maintenance without startup resetting it.
   ===================================================================== */

IF COL_LENGTH('Services', 'schedule_type') IS NULL
    ALTER TABLE Services ADD schedule_type VARCHAR(20) NOT NULL
        CONSTRAINT DF_Services_ScheduleType DEFAULT 'Single';
GO

IF COL_LENGTH('Services', 'interval_value') IS NULL
    ALTER TABLE Services ADD interval_value INT NULL;
GO

IF COL_LENGTH('Services', 'interval_unit') IS NULL
    ALTER TABLE Services ADD interval_unit VARCHAR(10) NULL;
GO

IF COL_LENGTH('Services', 'min_interval_value') IS NULL
    ALTER TABLE Services ADD min_interval_value INT NULL;
GO

IF COL_LENGTH('Services', 'max_interval_value') IS NULL
    ALTER TABLE Services ADD max_interval_value INT NULL;
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.extended_properties
    WHERE class = 0
      AND name = N'LittleErese_ConfigurableServiceIntervals_v1'
)
BEGIN
    /* Preserve the previous behavior for existing multi-session services. */
    UPDATE Services
    SET schedule_type = 'Fixed',
        interval_value = 1,
        interval_unit = 'Week',
        min_interval_value = 1,
        max_interval_value = 1
    WHERE default_total_sessions > 1;

    /* Capstone treatment defaults. These remain editable after migration. */
    UPDATE Services
    SET default_total_sessions = 3,
        schedule_type = 'Flexible',
        interval_value = 5,
        interval_unit = 'Week',
        min_interval_value = 4,
        max_interval_value = 6
    WHERE service_name IN ('PRP/Vampire Facial', 'PRP Vampire Facial', 'PRP Vampire Facial (EXAMPLE)');

    UPDATE Services
    SET schedule_type = 'Fixed',
        interval_value = 1,
        interval_unit = 'Week',
        min_interval_value = 1,
        max_interval_value = 1
    WHERE service_name = 'Tirzepatide';

    EXEC sys.sp_addextendedproperty
        @name = N'LittleErese_ConfigurableServiceIntervals_v1',
        @value = N'Completed';
END;
GO
