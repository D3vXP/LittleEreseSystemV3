/* Post-defense additive migration. Safe to run on an existing database. */
IF COL_LENGTH('dbo.AppointmentServices','service_date') IS NULL
    ALTER TABLE dbo.AppointmentServices ADD service_date DATE NULL;
IF COL_LENGTH('dbo.AppointmentServices','actual_started_at') IS NULL
    ALTER TABLE dbo.AppointmentServices ADD actual_started_at DATETIME NULL;
IF COL_LENGTH('dbo.AppointmentServices','actual_completed_at') IS NULL
    ALTER TABLE dbo.AppointmentServices ADD actual_completed_at DATETIME NULL;
IF OBJECT_ID('dbo.ServiceRescheduleHistory','U') IS NULL
BEGIN
 CREATE TABLE dbo.ServiceRescheduleHistory (
  reschedule_id INT IDENTITY PRIMARY KEY, appointment_service_id INT NOT NULL,
  appointment_id INT NOT NULL, old_date DATE NOT NULL, old_start TIME NOT NULL,
  new_date DATE NOT NULL, new_start TIME NOT NULL, reason NVARCHAR(500) NOT NULL,
  authorized_by INT NOT NULL, changed_at DATETIME NOT NULL DEFAULT GETDATE(),
  CONSTRAINT FK_SRH_Line FOREIGN KEY (appointment_service_id) REFERENCES AppointmentServices(appointment_service_id),
  CONSTRAINT FK_SRH_User FOREIGN KEY (authorized_by) REFERENCES Users(user_id));
END;
IF OBJECT_ID('dbo.ClientServiceScreenings','U') IS NULL
BEGIN
 CREATE TABLE dbo.ClientServiceScreenings (
  screening_id INT IDENTITY PRIMARY KEY, client_id INT NOT NULL,
  service_id INT NOT NULL, decision VARCHAR(20) NOT NULL
  CONSTRAINT CK_CSS_Decision CHECK (decision IN ('Pending','Approved','Declined')),
  health_snapshot NVARCHAR(MAX) NOT NULL, precaution_notes NVARCHAR(MAX) NOT NULL,
  reviewer_notes NVARCHAR(MAX) NULL, requested_by INT NOT NULL,
  reviewed_by INT NULL, reviewed_at DATETIME NULL,
  expires_at DATETIME NULL, created_at DATETIME NOT NULL DEFAULT GETDATE(),
  CONSTRAINT FK_CSS_Client FOREIGN KEY (client_id) REFERENCES Clients(client_id),
  CONSTRAINT FK_CSS_Service FOREIGN KEY (service_id) REFERENCES Services(service_id),
  CONSTRAINT FK_CSS_Requester FOREIGN KEY (requested_by) REFERENCES Users(user_id),
  CONSTRAINT FK_CSS_Reviewer FOREIGN KEY (reviewed_by) REFERENCES Users(user_id));
 CREATE INDEX IX_CSS_Current ON dbo.ClientServiceScreenings(client_id,service_id,created_at DESC);
END;
IF OBJECT_ID('dbo.ServicePrecautions','U') IS NULL
BEGIN
 CREATE TABLE dbo.ServicePrecautions (
  service_id INT NOT NULL PRIMARY KEY,
  precaution_notes NVARCHAR(MAX) NOT NULL,
  updated_by INT NULL, updated_at DATETIME NOT NULL DEFAULT GETDATE(),
  CONSTRAINT FK_SPrec_Service FOREIGN KEY (service_id) REFERENCES Services(service_id));
END;
IF OBJECT_ID('dbo.AppointmentAttendance','U') IS NULL
BEGIN
 CREATE TABLE dbo.AppointmentAttendance (
  attendance_id INT IDENTITY PRIMARY KEY, appointment_id INT NOT NULL UNIQUE,
  checked_in_at DATETIME NULL, checked_in_by INT NULL, released_at DATETIME NULL,
  released_by INT NULL, reason NVARCHAR(500) NULL,
  CONSTRAINT FK_AA_App FOREIGN KEY (appointment_id) REFERENCES Appointments(appointment_id));
END;
IF OBJECT_ID('dbo.PaymentReviews','U') IS NULL
BEGIN
 CREATE TABLE dbo.PaymentReviews (
  review_id INT IDENTITY PRIMARY KEY, payment_id INT NOT NULL,
  old_status VARCHAR(20) NOT NULL, new_status VARCHAR(20) NOT NULL,
  reviewed_by INT NOT NULL, review_note NVARCHAR(500) NOT NULL,
  reviewed_at DATETIME NOT NULL DEFAULT GETDATE(),
  CONSTRAINT FK_PR_Payment FOREIGN KEY (payment_id) REFERENCES Payments(payment_id),
  CONSTRAINT FK_PR_User FOREIGN KEY (reviewed_by) REFERENCES Users(user_id));
END;
IF OBJECT_ID('dbo.InstantServiceVisits','U') IS NULL
BEGIN
 CREATE TABLE dbo.InstantServiceVisits (
  visit_id INT IDENTITY PRIMARY KEY, client_id INT NOT NULL,
  service_id INT NOT NULL, technician_id INT NOT NULL, room_id INT NOT NULL,
  started_at DATETIME NULL, requested_at DATETIME NOT NULL DEFAULT GETDATE(),
  planned_start DATETIME NOT NULL, planned_end DATETIME NOT NULL,
  actual_completed_at DATETIME NULL, status VARCHAR(20) NOT NULL
      CONSTRAINT CK_ISV_Status CHECK (status IN ('Pending Payment','In Progress','Completed','Cancelled')),
  price DECIMAL(10,2) NOT NULL CHECK (price >= 0),
  payment_method VARCHAR(20) NOT NULL CHECK (payment_method IN ('Cash','GCash','Bank Transfer')),
  reference_number VARCHAR(100) NULL,
  verification_status VARCHAR(20) NOT NULL
      CONSTRAINT CK_ISV_Verification CHECK (verification_status IN ('Pending','Verified','Rejected')),
  recorded_by INT NOT NULL, verified_by INT NULL, verified_at DATETIME NULL,
  notes NVARCHAR(500) NULL,
  CONSTRAINT FK_ISV_Client FOREIGN KEY (client_id) REFERENCES Clients(client_id),
  CONSTRAINT FK_ISV_Service FOREIGN KEY (service_id) REFERENCES Services(service_id),
  CONSTRAINT FK_ISV_Tech FOREIGN KEY (technician_id) REFERENCES Users(user_id),
  CONSTRAINT FK_ISV_Room FOREIGN KEY (room_id) REFERENCES Rooms(room_id),
  CONSTRAINT FK_ISV_Recorder FOREIGN KEY (recorded_by) REFERENCES Users(user_id));
 CREATE INDEX IX_ISV_Schedule ON dbo.InstantServiceVisits(planned_start,planned_end,status);
END;
IF OBJECT_ID('dbo.InstantVisitEvents','U') IS NULL
BEGIN
 CREATE TABLE dbo.InstantVisitEvents (
  event_id INT IDENTITY PRIMARY KEY, visit_id INT NOT NULL,
  event_type VARCHAR(40) NOT NULL, user_id INT NOT NULL,
  note NVARCHAR(500) NULL, event_at DATETIME NOT NULL DEFAULT GETDATE(),
  CONSTRAINT FK_IVE_Visit FOREIGN KEY (visit_id) REFERENCES InstantServiceVisits(visit_id));
END;
IF OBJECT_ID('dbo.PostDefensePolicies','U') IS NULL
BEGIN
 CREATE TABLE dbo.PostDefensePolicies (
  policy_key VARCHAR(50) NOT NULL PRIMARY KEY, int_value INT NOT NULL,
  explanation NVARCHAR(300) NOT NULL);
END;
IF NOT EXISTS (SELECT 1 FROM dbo.PostDefensePolicies WHERE policy_key = 'LateGraceMinutes')
 INSERT dbo.PostDefensePolicies(policy_key,int_value,explanation)
 VALUES ('LateGraceMinutes',15,'Proposed configurable grace period; owner should approve.');
IF OBJECT_ID('dbo.StaffSpecialties','U') IS NULL
BEGIN
 CREATE TABLE dbo.StaffSpecialties(
  user_id INT NOT NULL, specialty VARCHAR(30) NOT NULL,
  CONSTRAINT PK_StaffSpecialties PRIMARY KEY(user_id,specialty),
  CONSTRAINT FK_StaffSpecialties_User FOREIGN KEY(user_id) REFERENCES Users(user_id),
  CONSTRAINT CK_StaffSpecialties_Allowed CHECK(specialty IN ('Aesthetician','Massage Therapist','Nurse')));
END;
INSERT StaffSpecialties(user_id,specialty)
SELECT u.user_id,u.specialty FROM Users u
WHERE u.specialty IN ('Aesthetician','Massage Therapist','Nurse') AND NOT EXISTS
 (SELECT 1 FROM StaffSpecialties x WHERE x.user_id=u.user_id AND x.specialty=u.specialty);

IF COL_LENGTH('dbo.InstantServiceVisits','assistant_nurse_id') IS NULL
    ALTER TABLE dbo.InstantServiceVisits ADD assistant_nurse_id INT NULL REFERENCES Users(user_id);
