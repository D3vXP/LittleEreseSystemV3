/* Migration 21 - Administrator recovery key.
   Stores only a salted hash of the recovery key (never the key itself) on the Admin account,
   so a forgotten Administrator password can be reset from the login screen without internet.
   Safe to run repeatedly and never touches existing data. */

IF COL_LENGTH('Users', 'recovery_key_hash') IS NULL
BEGIN
    ALTER TABLE Users ADD recovery_key_hash VARCHAR(255) NULL;
END
GO

IF COL_LENGTH('Users', 'recovery_key_created_at') IS NULL
BEGIN
    ALTER TABLE Users ADD recovery_key_created_at DATETIME NULL;
END
GO
