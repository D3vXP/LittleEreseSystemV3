/* Final physical room setup for Little Erese's.
   Safe to run repeatedly on both existing and fresh databases.

   Actual rooms/capacities:
     - Aesthetic Lobby     = 10
     - Diode Machine Room = 3
     - Facial Room        = 3
     - Massage Room #1    = 2
     - Massage Room #2    = 2
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

/* Make sure the five real treatment areas exist first. */
IF NOT EXISTS (SELECT 1 FROM Rooms WHERE room_name = 'Aesthetic Lobby')
    INSERT INTO Rooms (room_name, capacity, status) VALUES ('Aesthetic Lobby', 10, 'Available');
IF NOT EXISTS (SELECT 1 FROM Rooms WHERE room_name = 'Diode Machine Room')
    INSERT INTO Rooms (room_name, capacity, status) VALUES ('Diode Machine Room', 3, 'Available');
IF NOT EXISTS (SELECT 1 FROM Rooms WHERE room_name = 'Facial Room')
    INSERT INTO Rooms (room_name, capacity, status) VALUES ('Facial Room', 3, 'Available');
IF NOT EXISTS (SELECT 1 FROM Rooms WHERE room_name = 'Massage Room #1')
    INSERT INTO Rooms (room_name, capacity, status) VALUES ('Massage Room #1', 2, 'Available');
IF NOT EXISTS (SELECT 1 FROM Rooms WHERE room_name = 'Massage Room #2')
    INSERT INTO Rooms (room_name, capacity, status) VALUES ('Massage Room #2', 2, 'Available');

UPDATE Rooms SET capacity = 10, status = 'Available' WHERE room_name = 'Aesthetic Lobby';
UPDATE Rooms SET capacity = 3, status = 'Available' WHERE room_name = 'Diode Machine Room';
UPDATE Rooms SET capacity = 3, status = 'Available' WHERE room_name = 'Facial Room';
UPDATE Rooms SET capacity = 2, status = 'Available' WHERE room_name = 'Massage Room #1';
UPDATE Rooms SET capacity = 2, status = 'Available' WHERE room_name = 'Massage Room #2';

DECLARE @AestheticLobbyId INT = (SELECT room_id FROM Rooms WHERE room_name = 'Aesthetic Lobby');
DECLARE @DiodeRoomId INT = (SELECT room_id FROM Rooms WHERE room_name = 'Diode Machine Room');
DECLARE @FacialRoomId INT = (SELECT room_id FROM Rooms WHERE room_name = 'Facial Room');
DECLARE @Massage1Id INT = (SELECT room_id FROM Rooms WHERE room_name = 'Massage Room #1');

/* Preserve old appointment history while retiring only obsolete room names. */
UPDATE ar
SET room_id = @DiodeRoomId
FROM AppointmentRooms ar
INNER JOIN Rooms r ON r.room_id = ar.room_id
WHERE r.room_name = 'Diode Machine Lobby';

UPDATE ar
SET room_id = @Massage1Id
FROM AppointmentRooms ar
INNER JOIN Rooms r ON r.room_id = ar.room_id
WHERE r.room_name = 'Massage Room';

/* Remove mappings for retired names, then remove only those retired rooms. */
DELETE rsc
FROM RoomServiceCategories rsc
INNER JOIN Rooms r ON r.room_id = rsc.room_id
WHERE r.room_name IN ('Diode Machine Lobby', 'Massage Room');

DELETE FROM Rooms
WHERE room_name IN ('Diode Machine Lobby', 'Massage Room');

/* Rebuild mappings for the real room layout. */
DELETE rsc
FROM RoomServiceCategories rsc
INNER JOIN Rooms r ON r.room_id = rsc.room_id
WHERE r.room_name IN ('Aesthetic Lobby', 'Diode Machine Room', 'Facial Room', 'Massage Room #1', 'Massage Room #2');

/* Diode treatments. */
INSERT INTO RoomServiceCategories (room_id, category_id)
SELECT @DiodeRoomId, c.category_id
FROM ServiceCategories c
WHERE c.category_name = 'Hair Removal and Whitening';

/* Facial-room treatments. */
INSERT INTO RoomServiceCategories (room_id, category_id)
SELECT @FacialRoomId, c.category_id
FROM ServiceCategories c
WHERE c.category_name IN ('Facial','Face Beautification');

/* General aesthetic/chair/injection treatments use the Aesthetic Lobby. */
INSERT INTO RoomServiceCategories (room_id, category_id)
SELECT @AestheticLobbyId, c.category_id
FROM ServiceCategories c
WHERE c.category_name IN ('Botox','Glutathione','Slimming','Nails');

/* All massage categories may use either massage room. */
INSERT INTO RoomServiceCategories (room_id, category_id)
SELECT r.room_id, c.category_id
FROM Rooms r
CROSS JOIN ServiceCategories c
WHERE r.room_name IN ('Massage Room #1','Massage Room #2')
  AND c.category_name LIKE 'Massage%';

COMMIT TRANSACTION;
