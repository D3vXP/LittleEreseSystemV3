/* Capstone 2 workflow upgrade. Safe to run repeatedly on an existing demo database. */
IF COL_LENGTH('Users', 'specialty') IS NULL
    ALTER TABLE Users ADD specialty VARCHAR(30) NULL;
GO
UPDATE Users SET specialty =
    CASE WHEN LOWER(username) LIKE 'therapist%' OR LOWER(full_name) LIKE '%massage therapist%' THEN 'Massage Therapist'
         WHEN LOWER(username) LIKE 'nurse%' OR LOWER(full_name) LIKE '%nurse%' THEN 'Nurse'
         WHEN role = 'Staff' THEN 'Aesthetician'
         ELSE NULL END
WHERE specialty IS NULL;
GO
IF COL_LENGTH('Promotions', 'promo_price') IS NULL
    ALTER TABLE Promotions ADD promo_price DECIMAL(10,2) NULL;
GO
IF COL_LENGTH('Clients', 'health_info_on_form') IS NULL
    ALTER TABLE Clients ADD health_info_on_form BIT NOT NULL CONSTRAINT DF_Clients_HealthInfoOnForm DEFAULT 0;
GO
IF COL_LENGTH('AppointmentServices', 'scheduled_start_time') IS NULL
    ALTER TABLE AppointmentServices ADD scheduled_start_time TIME NULL;
GO
IF COL_LENGTH('AppointmentServices', 'scheduled_end_time') IS NULL
    ALTER TABLE AppointmentServices ADD scheduled_end_time TIME NULL;
GO
UPDATE x
SET scheduled_start_time = a.start_time,
    scheduled_end_time = a.end_time
FROM AppointmentServices x
INNER JOIN Appointments a ON a.appointment_id = x.appointment_id
WHERE x.scheduled_start_time IS NULL OR x.scheduled_end_time IS NULL;
GO
UPDATE Services SET duration_minutes = 30, default_total_sessions = 4
WHERE service_name = 'Tirzepatide';
GO
UPDATE Services SET duration_minutes = CAST(CEILING(duration_minutes / 15.0) * 15 AS int)
WHERE duration_minutes % 15 <> 0;
GO
UPDATE Rooms SET capacity = 10 WHERE room_name = 'Aesthetic Lobby';
UPDATE Rooms SET capacity = 3 WHERE room_name = 'Facial Room';
GO
/* Resource mapping: diode/facial are capped at 3; chair-based treatments can use up to 10. */
INSERT INTO RoomServiceCategories (room_id, category_id)
SELECT r.room_id, c.category_id
FROM Rooms r CROSS JOIN ServiceCategories c
WHERE ((r.room_name = 'Diode Machine Lobby' AND c.category_name IN ('Slimming','Hair Removal and Whitening'))
   OR (r.room_name = 'Facial Room' AND c.category_name IN ('Facial','Face Beautification'))
   OR (r.room_name = 'Aesthetic Lobby' AND c.category_name IN ('Botox','Glutathione','Nails'))
   OR (r.room_name = 'Massage Room' AND c.category_name LIKE 'Massage%'))
AND NOT EXISTS (SELECT 1 FROM RoomServiceCategories x WHERE x.room_id=r.room_id AND x.category_id=c.category_id);
GO
