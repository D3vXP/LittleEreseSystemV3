-- Service-specific room permissions. Existing category-room mappings remain the default.
-- An explicit mapping for a service restricts it to selected rooms in its category.
IF OBJECT_ID(N'dbo.ServiceRoomAssignments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ServiceRoomAssignments
    (
        service_id INT NOT NULL,
        room_id INT NOT NULL,
        created_at DATETIME NOT NULL CONSTRAINT DF_ServiceRoomAssignments_created DEFAULT GETDATE(),
        CONSTRAINT PK_ServiceRoomAssignments PRIMARY KEY (service_id, room_id),
        CONSTRAINT FK_ServiceRoomAssignments_Service FOREIGN KEY (service_id) REFERENCES dbo.Services(service_id),
        CONSTRAINT FK_ServiceRoomAssignments_Room FOREIGN KEY (room_id) REFERENCES dbo.Rooms(room_id)
    );
END;
