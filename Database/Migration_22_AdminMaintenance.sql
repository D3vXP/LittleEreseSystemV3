/* Post-defense: personal staff logins, open specialization catalog, service qualification mapping.
   Non-destructive and safe to rerun against existing LocalDB installations. */
IF OBJECT_ID('dbo.StaffSpecializationCatalog','U') IS NULL
BEGIN
 CREATE TABLE dbo.StaffSpecializationCatalog (
  specialty VARCHAR(30) NOT NULL PRIMARY KEY,
  is_active BIT NOT NULL CONSTRAINT DF_StaffSpecializationCatalog_active DEFAULT(1),
  created_at DATETIME NOT NULL CONSTRAINT DF_StaffSpecializationCatalog_created DEFAULT(GETDATE())
 );
END;
GO
INSERT dbo.StaffSpecializationCatalog(specialty)
SELECT src.specialty FROM (VALUES('Aesthetician'),('Massage Therapist'),('Nurse')) src(specialty)
WHERE NOT EXISTS (SELECT 1 FROM dbo.StaffSpecializationCatalog x WHERE x.specialty=src.specialty);
GO
/* Existing personal qualification rows, if any, must remain in the catalog. */
INSERT dbo.StaffSpecializationCatalog(specialty)
SELECT DISTINCT sp.specialty FROM dbo.StaffSpecialties sp
WHERE NOT EXISTS (SELECT 1 FROM dbo.StaffSpecializationCatalog x WHERE x.specialty=sp.specialty);
GO
DECLARE @staffCheck SYSNAME;
SELECT TOP 1 @staffCheck = cc.name FROM sys.check_constraints cc
WHERE cc.parent_object_id = OBJECT_ID('dbo.StaffSpecialties')
 AND cc.definition LIKE '%Aesthetician%' AND cc.definition LIKE '%Massage Therapist%';
IF @staffCheck IS NOT NULL EXEC('ALTER TABLE dbo.StaffSpecialties DROP CONSTRAINT ['+@staffCheck+']');
GO
DECLARE @userCheck SYSNAME;
SELECT TOP 1 @userCheck = cc.name FROM sys.check_constraints cc
WHERE cc.parent_object_id = OBJECT_ID('dbo.Users')
 AND cc.definition LIKE '%Aesthetician%' AND cc.definition LIKE '%Massage Therapist%';
IF @userCheck IS NOT NULL EXEC('ALTER TABLE dbo.Users DROP CONSTRAINT ['+@userCheck+']');
GO
IF COL_LENGTH('dbo.ServiceCategories','required_specialty') IS NULL
 ALTER TABLE dbo.ServiceCategories ADD required_specialty VARCHAR(30) NULL;
GO
UPDATE dbo.ServiceCategories SET required_specialty =
 CASE WHEN category_name LIKE 'Massage%' THEN 'Massage Therapist' ELSE 'Aesthetician' END
WHERE required_specialty IS NULL;
GO
/* Disable only the known historical shared identity. Keep all of its past audit records intact. */
UPDATE dbo.Users SET can_login=0, status='Inactive'
WHERE LOWER(username)='staff' AND is_technician=0
 AND full_name IN ('Front Desk Staff','Sample Front Desk Staff');
GO
/* Re-enable existing individually identifiable technician logins only when a real password hash exists. */
UPDATE dbo.Users SET can_login=1
WHERE is_technician=1 AND role='Staff' AND status='Active'
 AND password_hash IS NOT NULL AND LEN(password_hash)>20;
GO
