using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Data
{
    internal sealed class ServiceMove
    {
        public int LineId { get; set; }
        public DateTime Date { get; set; }
        public TimeSpan Start { get; set; }
        public int TechnicianId { get; set; }
    }

    /// <summary>
    /// Individual service moves, retaining the booking's original payment allocations.
    /// Availability previews are advisory; every selected move is checked again while
    /// holding the database transaction before any update can commit.
    /// </summary>
    internal static class ServiceReschedulingRepository
    {
        private const string LineSql = @"SELECT x.appointment_service_id, x.appointment_id, x.service_id,
 x.status AS line_status, a.status AS appointment_status, a.client_id,
 s.service_name, s.duration_minutes, c.category_name,
 ISNULL(x.service_date,a.appointment_date) AS old_date,
 ISNULL(x.scheduled_start_time,a.start_time) AS old_start,
 ISNULL(x.scheduled_end_time,a.end_time) AS old_end,
 ISNULL(tech.user_id,0) AS technician_id, ISNULL(tech.full_name,'Unassigned') AS technician,
 ISNULL(nurse.user_id,0) AS nurse_id, ISNULL(room.room_id,0) AS room_id,
 ISNULL(room.room_name,'Unassigned') AS room_name
FROM AppointmentServices x
JOIN Appointments a ON a.appointment_id=x.appointment_id
JOIN Services s ON s.service_id=x.service_id
JOIN ServiceCategories c ON c.category_id=s.category_id
OUTER APPLY (SELECT TOP 1 ast.user_id,u.full_name
 FROM AppointmentStaff ast JOIN Users u ON u.user_id=ast.user_id
 WHERE ast.appointment_service_id=x.appointment_service_id AND ast.status='Assigned'
 AND ISNULL(u.specialty,'')<>'Nurse' ORDER BY ast.appointment_staff_id) tech
OUTER APPLY (SELECT TOP 1 ast.user_id
 FROM AppointmentStaff ast JOIN Users u ON u.user_id=ast.user_id
 WHERE ast.appointment_service_id=x.appointment_service_id AND ast.status='Assigned'
 AND (u.specialty='Nurse' OR EXISTS(SELECT 1 FROM StaffSpecialties sp
     WHERE sp.user_id=u.user_id AND sp.specialty='Nurse'))
 ORDER BY ast.appointment_staff_id) nurse
OUTER APPLY (SELECT TOP 1 ar.room_id,r.room_name
 FROM AppointmentRooms ar JOIN Rooms r ON r.room_id=ar.room_id
 WHERE ar.appointment_service_id=x.appointment_service_id
 ORDER BY CASE WHEN ar.status='Released' THEN 1 ELSE 0 END, ar.appointment_room_id) room";

        private static SqlParameter P(string name, object value) { return Db.P(name, value); }
        private static string SqlTime(TimeSpan t) { return t.ToString(@"hh\:mm\:ss"); }
        private static TimeSpan Time(object value) { return value is TimeSpan ? (TimeSpan)value : TimeSpan.Parse(Convert.ToString(value)); }

        public static DataTable GetBookedServices(int appointmentId)
        {
            return Db.Query(LineSql + " WHERE x.appointment_id=@appointment ORDER BY x.appointment_service_id",
                P("@appointment", appointmentId));
        }

        private static DataRow Fetch(SqlConnection c, SqlTransaction t, int lineId)
        {
            DataTable table=Db.Query(c,t,LineSql+" WHERE x.appointment_service_id=@line",
                P("@line",lineId));
            if(table.Rows.Count==0) throw new InvalidOperationException("Booked service not found.");
            return table.Rows[0];
        }

        public static DataTable QualifiedStaff(int serviceId)
        {
            DataRow svc=ServiceRepository.GetById(serviceId);
            if(svc==null) return new DataTable();
            return UserRepository.GetActiveStaffBySpecialty(
                UserRepository.RequiredSpecialtyForCategory(Db.Get<string>(svc["category_name"])));
        }

        private static void Validate(SqlConnection c, SqlTransaction t, DataRow row, ServiceMove move)
        {
            int lineId=Db.Get<int>(row["appointment_service_id"]);
            int clientId=Db.Get<int>(row["client_id"]);
            int nurse=Db.Get<int>(row["nurse_id"]);
            int room=Db.Get<int>(row["room_id"]);
            int duration=Db.Get<int>(row["duration_minutes"],30);
            int serviceId=Db.Get<int>(row["service_id"]);
            int technician=move.TechnicianId;
            if(!string.Equals(Db.Get<string>(row["line_status"]),"Pending",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Only unused services may be rescheduled.");
            string parent=Db.Get<string>(row["appointment_status"]);
            if(parent=="Cancelled" || parent=="No Show" || parent=="Completed")
                throw new InvalidOperationException("This booking is closed.");
            if(move.Date.Date<DateTime.Today || (move.Date.Date==DateTime.Today && move.Start<=DateTime.Now.TimeOfDay))
                throw new InvalidOperationException("Select a future date and time.");
            if(room<=0 || technician<=0 || duration<=0)
                throw new InvalidOperationException("A qualified staff member, room and valid service duration are required.");
            bool massage=Db.Get<string>(row["category_name"],"").StartsWith("Massage",StringComparison.OrdinalIgnoreCase);
            TimeSpan start=move.Start;
            TimeSpan end=start.Add(TimeSpan.FromMinutes(duration));
            if(start<(massage?AppointmentRepository.MassageOpening:AppointmentRepository.AestheticOpening) ||
                end>(massage?AppointmentRepository.MassageClosing:AppointmentRepository.AestheticClosing) || end.Days>0)
                throw new InvalidOperationException("The service would exceed department business hours.");
            string specialty=UserRepository.RequiredSpecialtyForCategory(Db.Get<string>(row["category_name"]));
            int matches=Convert.ToInt32(Db.Scalar(c,t,@"SELECT COUNT(*) FROM Users u WHERE u.user_id=@staff
AND u.is_technician=1 AND u.status='Active' AND (u.specialty=@need OR EXISTS
 (SELECT 1 FROM StaffSpecialties sp WHERE sp.user_id=u.user_id AND sp.specialty=@need))",
                P("@staff",technician),P("@need",specialty)));
            if(matches==0) throw new InvalidOperationException("Selected staff is inactive or not qualified for this service.");
            if(AppointmentRepository.ServiceRequiresNurseAssistant(serviceId))
            {
                if(nurse<=0 || nurse==technician)
                    throw new InvalidOperationException("This invasive service must retain a separate Nurse support assignment.");
                int validNurse=Convert.ToInt32(Db.Scalar(c,t,@"SELECT COUNT(*) FROM Users u WHERE u.user_id=@nurse
AND u.is_technician=1 AND u.status='Active' AND (u.specialty='Nurse' OR EXISTS
 (SELECT 1 FROM StaffSpecialties sp WHERE sp.user_id=u.user_id AND sp.specialty='Nurse'))",
                    P("@nurse",nurse)));
                if(validNurse==0) throw new InvalidOperationException("Assigned nurse must remain active and qualified.");
            }
            else nurse=0;
            int capacity=Convert.ToInt32(Db.Scalar(c,t,@"SELECT ISNULL(MAX(r.capacity),0) FROM Rooms r
JOIN RoomServiceCategories rc ON rc.room_id=r.room_id
JOIN Services s ON s.category_id=rc.category_id
WHERE r.room_id=@room AND r.status='Available' AND s.service_id=@service
AND (NOT EXISTS(SELECT 1 FROM ServiceRoomAssignments WHERE service_id=@service)
 OR EXISTS(SELECT 1 FROM ServiceRoomAssignments sra WHERE sra.service_id=@service AND sra.room_id=@room))",
                P("@room",room),P("@service",serviceId)));
            if(capacity<=0) throw new InvalidOperationException("The previously assigned room is no longer available for this service.");

            object conflicts=Db.Scalar(c,t,@"SELECT COUNT(*) FROM AppointmentServices x
JOIN Appointments a ON a.appointment_id=x.appointment_id
WHERE x.appointment_service_id<>@line AND x.status='Pending'
 AND a.status IN ('Upcoming','Ongoing','Rescheduled')
 AND EXISTS(SELECT 1 FROM AppointmentRooms live WHERE live.appointment_service_id=x.appointment_service_id AND live.status<>'Released')
 AND ISNULL(x.service_date,a.appointment_date)=@day
 AND ISNULL(x.scheduled_start_time,a.start_time)<CAST(@end AS time)
 AND ISNULL(x.scheduled_end_time,a.end_time)>CAST(@start AS time)
 AND (a.client_id=@client OR EXISTS(SELECT 1 FROM AppointmentStaff st
       WHERE st.appointment_service_id=x.appointment_service_id AND st.status='Assigned'
       AND st.user_id IN (@staff,@nurse)))",
                P("@line",lineId),P("@day",move.Date.Date),P("@start",SqlTime(start)),P("@end",SqlTime(end)),
                P("@client",clientId),P("@staff",technician),P("@nurse",nurse));
            if(Convert.ToInt32(conflicts)>0) throw new InvalidOperationException("Client, staff or nurse has another appointment in this timeslot.");
            conflicts=Db.Scalar(c,t,@"SELECT COUNT(*) FROM InstantServiceVisits v
WHERE v.status IN ('In Progress','Pending Payment') AND v.planned_start<@end AND v.planned_end>@start
AND (v.client_id=@client OR v.technician_id IN (@staff,@nurse) OR v.assistant_nurse_id IN (@staff,@nurse))",
                P("@start",move.Date.Date.Add(start)),P("@end",move.Date.Date.Add(end)),
                P("@client",clientId),P("@staff",technician),P("@nurse",nurse));
            if(Convert.ToInt32(conflicts)>0) throw new InvalidOperationException("A walk-in overlaps the client or assigned staff.");
            int roomBooked=Convert.ToInt32(Db.Scalar(c,t,@"SELECT COUNT(DISTINCT x.appointment_service_id)
FROM AppointmentRooms ar JOIN AppointmentServices x ON x.appointment_service_id=ar.appointment_service_id
JOIN Appointments a ON a.appointment_id=x.appointment_id
WHERE ar.room_id=@room AND ar.status<>'Released' AND x.appointment_service_id<>@line
 AND x.status='Pending' AND a.status IN ('Upcoming','Ongoing','Rescheduled')
 AND ISNULL(x.service_date,a.appointment_date)=@day
 AND ISNULL(x.scheduled_start_time,a.start_time)<CAST(@end AS time)
 AND ISNULL(x.scheduled_end_time,a.end_time)>CAST(@start AS time)",
                P("@room",room),P("@line",lineId),P("@day",move.Date.Date),P("@start",SqlTime(start)),P("@end",SqlTime(end))));
            int walkInRoom=Convert.ToInt32(Db.Scalar(c,t,@"SELECT COUNT(*) FROM InstantServiceVisits
WHERE room_id=@room AND status IN ('In Progress','Pending Payment')
AND planned_start<@end AND planned_end>@start",P("@room",room),
                P("@start",move.Date.Date.Add(start)),P("@end",move.Date.Date.Add(end))));
            if(roomBooked+walkInRoom>=capacity)
                throw new InvalidOperationException("The assigned room has reached its capacity at this time.");
        }

        /// <summary>Preview available 15-minute starting times for a specific service, staff and date.</summary>
        public static List<TimeSpan> AvailableTimes(int lineId, DateTime day, int technicianId)
        {
            List<TimeSpan> slots=new List<TimeSpan>();
            if(day.Date<DateTime.Today || technicianId<=0) return slots;
            Db.InTransaction(delegate(SqlConnection c,SqlTransaction t)
            {
                DataRow row=Fetch(c,t,lineId);
                bool massage=Db.Get<string>(row["category_name"],"").StartsWith("Massage",StringComparison.OrdinalIgnoreCase);
                TimeSpan first=massage?AppointmentRepository.MassageOpening:AppointmentRepository.AestheticOpening;
                TimeSpan last=massage?AppointmentRepository.MassageClosing:AppointmentRepository.AestheticClosing;
                for(TimeSpan time=first;time<last;time=time.Add(TimeSpan.FromMinutes(15)))
                {
                    try { Validate(c,t,row,new ServiceMove{LineId=lineId,Date=day.Date,Start=time,TechnicianId=technicianId});slots.Add(time); }
                    catch(InvalidOperationException) { /* An unavailable time is omitted from the picker. */ }
                }
            });
            return slots;
        }

        public static void Save(IList<ServiceMove> selected, string reason)
        {
            if(!Session.IsAdmin) throw new InvalidOperationException("Only administrators may reschedule booked services.");
            if(selected==null || selected.Count==0) throw new InvalidOperationException("Add at least one service to the rescheduling overview.");
            if(string.IsNullOrWhiteSpace(reason)) throw new InvalidOperationException("An administrative reason is required.");
            HashSet<int> seen=new HashSet<int>();
            int owner=0;
            foreach(ServiceMove move in selected)
                if(move.LineId<=0 || !seen.Add(move.LineId)) throw new InvalidOperationException("A service was selected twice.");
            Db.InTransaction(delegate(SqlConnection c,SqlTransaction t)
            {
                foreach(ServiceMove move in selected)
                {
                    // Serialize edits of the same service line, including concurrent administrators.
                    object locked=Db.Scalar(c,t,@"SELECT appointment_service_id FROM AppointmentServices WITH(UPDLOCK,HOLDLOCK)
WHERE appointment_service_id=@line",P("@line",move.LineId));
                    if(locked==null || locked==DBNull.Value)
                        throw new InvalidOperationException("A selected service no longer exists.");
                    DataRow row=Fetch(c,t,move.LineId);
                    int appointmentId=Db.Get<int>(row["appointment_id"]);
                    if(owner!=0 && owner!=appointmentId) throw new InvalidOperationException("Every selected service must belong to the same booking.");
                    owner=appointmentId;
                    Validate(c,t,row,move);
                    int oldStaff=Db.Get<int>(row["technician_id"]);
                    if(oldStaff<=0) throw new InvalidOperationException("This service has no active assigned technician.");
                    if(move.Date.Date==Db.Get<DateTime>(row["old_date"]).Date &&
                       move.Start==Time(row["old_start"]) && move.TechnicianId==oldStaff)
                        throw new InvalidOperationException("Select a different date, time or staff member for the service you are moving.");
                    int changed=Db.Execute(c,t,@"UPDATE AppointmentServices SET service_date=@day,
 scheduled_start_time=CAST(@start AS time), scheduled_end_time=CAST(@end AS time)
 WHERE appointment_service_id=@line AND status='Pending'",
                       P("@day",move.Date.Date),P("@start",SqlTime(move.Start)),
                       P("@end",SqlTime(move.Start.Add(TimeSpan.FromMinutes(Db.Get<int>(row["duration_minutes"]))))),P("@line",move.LineId));
                    if(changed!=1) throw new InvalidOperationException("The service was changed by another user. Reload Scheduling.");
                    if(oldStaff!=move.TechnicianId)
                    {
                        changed=Db.Execute(c,t,@"UPDATE AppointmentStaff SET user_id=@newstaff
 WHERE appointment_service_id=@line AND user_id=@oldstaff AND status='Assigned'",
                           P("@newstaff",move.TechnicianId),P("@line",move.LineId),P("@oldstaff",oldStaff));
                        if(changed!=1) throw new InvalidOperationException("Could not change the service's assigned technician.");
                    }
                    Db.Execute(c,t,@"UPDATE AppointmentRooms SET status='Reserved'
 WHERE appointment_service_id=@line",P("@line",move.LineId));
                    Db.Execute(c,t,@"INSERT ServiceRescheduleHistory
(appointment_service_id,appointment_id,old_date,old_start,new_date,new_start,reason,authorized_by)
VALUES(@line,@appointment,@old_date,@old_start,@new_date,@new_start,@reason,@user)",
                        P("@line",move.LineId),P("@appointment",appointmentId),
                        P("@old_date",Db.Get<DateTime>(row["old_date"]).Date),P("@old_start",SqlTime(Time(row["old_start"]))),
                        P("@new_date",move.Date.Date),P("@new_start",SqlTime(move.Start)),
                        P("@reason",reason.Trim()+"; technician "+oldStaff+" -> "+move.TechnicianId),P("@user",Session.UserId));
                }
            });
            foreach(ServiceMove move in selected)
                ActivityRepository.Log(Session.UserId,"Reschedule Service","Appointments",
                    "Service line #"+move.LineId+" moved to "+move.Date.ToString("MMM dd, yyyy")+" "+
                    DateTime.Today.Add(move.Start).ToString("h:mm tt")+"; technician #"+move.TechnicianId+
                    "; administrator reason: "+reason.Trim());
        }
    }
}
