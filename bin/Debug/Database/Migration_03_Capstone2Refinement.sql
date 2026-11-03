/* Capstone 2 refinement. Safe to run repeatedly. */

/* Diode capacity applies to hair-removal/whitening treatments, not every Slimming service
   (for example Tirzepatide is an injection and must not consume a diode slot). */
DELETE rsc
FROM RoomServiceCategories rsc
INNER JOIN Rooms r ON r.room_id = rsc.room_id
INNER JOIN ServiceCategories c ON c.category_id = rsc.category_id
WHERE r.room_name = 'Diode Machine Lobby' AND c.category_name = 'Slimming';
GO

/* General slimming treatments use the aesthetic treatment area unless a more specific resource
   is configured later by the clinic. */
INSERT INTO RoomServiceCategories (room_id, category_id)
SELECT r.room_id, c.category_id
FROM Rooms r CROSS JOIN ServiceCategories c
WHERE r.room_name = 'Aesthetic Lobby' AND c.category_name = 'Slimming'
  AND NOT EXISTS (
      SELECT 1 FROM RoomServiceCategories x
      WHERE x.room_id = r.room_id AND x.category_id = c.category_id
  );
GO

/* Keep the resource limits requested for the final-defense workflow. */
UPDATE Rooms SET capacity = 3 WHERE room_name = 'Diode Machine Lobby';
UPDATE Rooms SET capacity = 3 WHERE room_name = 'Facial Room';
UPDATE Rooms SET capacity = 10 WHERE room_name = 'Aesthetic Lobby';
GO

/* Keep service lengths on a predictable 15-minute grid. Tirzepatide is explicitly 30 minutes. */
UPDATE Services SET duration_minutes = 30 WHERE service_name = 'Tirzepatide';
UPDATE Services SET duration_minutes = CAST(CEILING(duration_minutes / 15.0) * 15 AS int)
WHERE duration_minutes % 15 <> 0;
GO
