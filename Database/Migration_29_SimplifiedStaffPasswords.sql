/* ONE-TIME temporary password update for seven paper-aligned staff identities.
   Each staff member has a DIFFERENT temporary password (Staff@123 role suffix).
   Existing LocalDB installations may have already applied Migration_28, so the
   2026-12-04 migration is independent and guarded by its own database marker.
   This changes ONLY the seven named Staff passwords; it never changes Admin.
   Remove the PRIVATE credentials sheet from final capstone deliverables.
   Run this only after backing up LocalDB. Each password should be changed
   by the user or authorized administrator immediately after initial access.
*/
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties
               WHERE class=0 AND name=N'LEAS_SimplifiedStaffPasswords_20261204')
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE role='Admin' AND status='Active' AND can_login=1)
            THROW 51301, 'Active administrator missing; staff password update stopped.', 1;

        DECLARE @RosterPasswords TABLE
          (username VARCHAR(50) PRIMARY KEY,password_hash VARCHAR(255) NOT NULL);
        INSERT INTO @RosterPasswords(username,password_hash) VALUES
        ('aesthetician1','PBKDF2$100000$OT36T+mkc8F8/a2Db6GX0Q==$Nh+DHa5CX032UbrCJzzBM7JWLu5RzuChMQ5etWn3pLc='),
        ('aesthetician2','PBKDF2$100000$4QJwSfVC5N61PEejG807Dg==$Q5xJIdpZ2iAoGyDiRFmaHd5tYtgbSS+xXoaQCaAM2rQ='),
        ('aesthetician3','PBKDF2$100000$sUsTsV3EmJdAQ8hKop6cgQ==$REb+LwGIdHnj88vrLPb+O8v8KOA9gvsfwk25wNLZtIo='),
        ('aesthetician4','PBKDF2$100000$4ZHsa/np+vz+TJ0BmjD4hQ==$4mVlpbCag17jRQtyRSEgfPqBNQwwNdsG1LwLP1ant/c='),
        ('massage1','PBKDF2$100000$lGbQ8TJviwHXzoy6Hb2mwg==$3FW0Kqpc3YlVsb5gB1FCLLLSwCRPZwIJ4vLFlxXNUko='),
        ('massage2','PBKDF2$100000$X6l6EX7+uorBzZK5uquDaw==$NOOQmwxc21nFlLtgSCWxt7P2IVRnAM1kb4YLtXBI1+g='),
        ('nurse','PBKDF2$100000$aSGmvpWXpphPdn53KhiRww==$cRc3u/G2jcpCmsElIQPcGBkuaWEMD4R4s12BQbmGUTI=');

        /* Update only existing staff identities; do not reactivate a deliberately
           disabled account or fail startup if a staff member has been retired. */
        UPDATE u SET password_hash=r.password_hash
        FROM dbo.Users u INNER JOIN @RosterPasswords r ON LOWER(u.username)=r.username
        WHERE u.role='Staff';

        IF OBJECT_ID('dbo.AccountRecovery','U') IS NOT NULL
            DELETE a FROM dbo.AccountRecovery a
            INNER JOIN dbo.Users u ON a.user_id=u.user_id
            INNER JOIN @RosterPasswords r ON LOWER(u.username)=r.username;

        EXEC sys.sp_addextendedproperty
          @name=N'LEAS_SimplifiedStaffPasswords_20261204',
          @value=N'One-time personal staff temporary-password update';
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
