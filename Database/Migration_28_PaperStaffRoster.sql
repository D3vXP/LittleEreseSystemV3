/* ONE-TIME PAPER-ALIGNED STAFF ROSTER (7 individual staff accounts).
   Four aestheticians, two massage therapists, one nurse, per capstone paper.
   No client, appointment, payment, or administrator record is deleted here.
   Existing recognized roster identities receive a new temporary password ONCE.
   Change all temporary passwords immediately using Staff Accounts.
   Never rerun after the one-time marker exists.
*/
IF NOT EXISTS(SELECT 1 FROM sys.extended_properties
              WHERE class=0 AND name=N'LEAS_PaperRoster_SevenStaff_20261202')
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRY
        BEGIN TRANSACTION;
        IF NOT EXISTS(SELECT 1 FROM dbo.Users
                      WHERE role='Admin' AND status='Active' AND can_login=1)
            THROW 51210, 'No active administrator account. Roster initialization stopped.', 1;
        IF OBJECT_ID('dbo.StaffSpecialties','U') IS NULL
            THROW 51211, 'Missing StaffSpecialties. Apply earlier migrations first.', 1;

        DECLARE @Roster TABLE
          (full_name VARCHAR(100),username VARCHAR(50) PRIMARY KEY,
           specialty VARCHAR(30),password_hash VARCHAR(255));
        INSERT @Roster(full_name,username,specialty,password_hash) VALUES
    ('Aesthetician 1','aesthetician1','Aesthetician','PBKDF2$100000$OT36T+mkc8F8/a2Db6GX0Q==$Nh+DHa5CX032UbrCJzzBM7JWLu5RzuChMQ5etWn3pLc='),
    ('Aesthetician 2','aesthetician2','Aesthetician','PBKDF2$100000$4QJwSfVC5N61PEejG807Dg==$Q5xJIdpZ2iAoGyDiRFmaHd5tYtgbSS+xXoaQCaAM2rQ='),
    ('Aesthetician 3','aesthetician3','Aesthetician','PBKDF2$100000$sUsTsV3EmJdAQ8hKop6cgQ==$REb+LwGIdHnj88vrLPb+O8v8KOA9gvsfwk25wNLZtIo='),
    ('Aesthetician 4','aesthetician4','Aesthetician','PBKDF2$100000$4ZHsa/np+vz+TJ0BmjD4hQ==$4mVlpbCag17jRQtyRSEgfPqBNQwwNdsG1LwLP1ant/c='),
    ('Massage Therapist 1','massage1','Massage Therapist','PBKDF2$100000$lGbQ8TJviwHXzoy6Hb2mwg==$3FW0Kqpc3YlVsb5gB1FCLLLSwCRPZwIJ4vLFlxXNUko='),
    ('Massage Therapist 2','massage2','Massage Therapist','PBKDF2$100000$X6l6EX7+uorBzZK5uquDaw==$NOOQmwxc21nFlLtgSCWxt7P2IVRnAM1kb4YLtXBI1+g='),
    ('Nurse','nurse','Nurse','PBKDF2$100000$aSGmvpWXpphPdn53KhiRww==$cRc3u/G2jcpCmsElIQPcGBkuaWEMD4R4s12BQbmGUTI=');

        /* Never overwrite a user who happens to share a roster username but
           is not a staff role, or whose name conflicts with the paper roster. */
        IF EXISTS(
          SELECT 1 FROM dbo.Users u JOIN @Roster r ON LOWER(u.username)=r.username
          WHERE u.role<>'Staff'
            OR (u.full_name<>r.full_name AND u.full_name NOT LIKE 'Sample %')
        ) THROW 51212, 'A roster username conflicts with an existing account. No changes made.', 1;

        UPDATE u SET full_name=r.full_name,role='Staff',specialty=r.specialty,
                     is_technician=1,can_login=1,status='Active',
                     password_hash=r.password_hash
        FROM dbo.Users u INNER JOIN @Roster r ON LOWER(u.username)=r.username
        WHERE u.role='Staff';

        INSERT dbo.Users(full_name,username,password_hash,role,specialty,
                         contact_number,can_login,is_technician,status)
        SELECT r.full_name,r.username,r.password_hash,'Staff',r.specialty,
               NULL,1,1,'Active'
        FROM @Roster r WHERE NOT EXISTS
          (SELECT 1 FROM dbo.Users u WHERE LOWER(u.username)=r.username);

        IF OBJECT_ID('dbo.StaffSpecializationCatalog','U') IS NOT NULL
        BEGIN
            INSERT dbo.StaffSpecializationCatalog(specialty)
            SELECT s.specialty FROM (VALUES ('Aesthetician'),('Massage Therapist'),('Nurse')) s(specialty)
            WHERE NOT EXISTS (SELECT 1 FROM dbo.StaffSpecializationCatalog c
                              WHERE c.specialty=s.specialty);
            UPDATE dbo.StaffSpecializationCatalog SET is_active=1
            WHERE specialty IN ('Aesthetician','Massage Therapist','Nurse');
        END;

        /* Preserve other approved qualifications for existing profiles. */
        INSERT dbo.StaffSpecialties(user_id,specialty)
        SELECT u.user_id,r.specialty FROM @Roster r
        INNER JOIN dbo.Users u ON LOWER(u.username)=r.username
        WHERE NOT EXISTS
           (SELECT 1 FROM dbo.StaffSpecialties s WHERE s.user_id=u.user_id
                                                 AND s.specialty=r.specialty);

        /* Old recovery requests should no longer authorize prior passwords. */
        IF OBJECT_ID('dbo.AccountRecovery','U') IS NOT NULL
            DELETE a FROM dbo.AccountRecovery a JOIN dbo.Users u ON u.user_id=a.user_id
            JOIN @Roster r ON LOWER(u.username)=r.username;

        IF (SELECT COUNT(*) FROM dbo.Users u JOIN @Roster r
            ON LOWER(u.username)=r.username WHERE u.role='Staff' AND u.status='Active'
            AND u.can_login=1 AND u.is_technician=1) <> 7
            THROW 51213, 'Could not provision all seven staff members. Changes rolled back.', 1;

        EXEC sys.sp_addextendedproperty
          @name=N'LEAS_PaperRoster_SevenStaff_20261202',
          @value=N'Created/reissued seven personal staff accounts from paper';
        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
