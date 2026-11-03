/* Shared login / technician flags. Safe on old databases and does not rewrite future accounts. */

IF COL_LENGTH('Users', 'can_login') IS NULL
BEGIN
    ALTER TABLE Users ADD can_login BIT NOT NULL
        CONSTRAINT DF_Users_can_login DEFAULT 1 WITH VALUES;
END;
GO

IF COL_LENGTH('Users', 'is_technician') IS NULL
BEGIN
    ALTER TABLE Users ADD is_technician BIT NOT NULL
        CONSTRAINT DF_Users_is_technician DEFAULT 0 WITH VALUES;
END;
GO

IF NOT EXISTS
(
    SELECT 1 FROM sys.extended_properties
    WHERE class = 0 AND name = N'LittleErese_SharedAccountNormalization_20261029'
)
BEGIN
    /* Existing specialty staff from old builds are technician identities. */
    UPDATE Users
    SET can_login = 0, is_technician = 1
    WHERE role = 'Staff'
      AND specialty IN ('Aesthetician','Massage Therapist','Nurse');

    /* Admin remains a login identity and is never used as a technician. */
    UPDATE Users
    SET can_login = 1, is_technician = 0, specialty = NULL
    WHERE role = 'Admin';

    EXEC sys.sp_addextendedproperty
        @name = N'LittleErese_SharedAccountNormalization_20261029',
        @value = N'Completed';
END;
GO
