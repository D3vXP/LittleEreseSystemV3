/* One-time recovery codes per account. Codes are stored only as salted hashes. */
IF OBJECT_ID('dbo.AccountRecovery', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.AccountRecovery
    (
        user_id INT NOT NULL PRIMARY KEY REFERENCES dbo.Users(user_id),
        code_hash NVARCHAR(250) NOT NULL,
        failed_attempts INT NOT NULL CONSTRAINT DF_AccountRecovery_attempts DEFAULT(0),
        locked_until_utc DATETIME NULL,
        issued_at_utc DATETIME NOT NULL CONSTRAINT DF_AccountRecovery_issued DEFAULT(GETUTCDATE())
    );
END;
GO
