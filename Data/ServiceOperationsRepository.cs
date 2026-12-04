using System;
using System.Data;
using System.Collections.Generic;
using System.Data.SqlClient;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Data
{
    /// <summary>Walk-in visits, scheduling, arrival handling and payment transactions.</summary>
    internal sealed class InstantServiceLine
    {
        public int ServiceId { get; set; }
        public int TechnicianId { get; set; }
        public int NurseId { get; set; }
        public int RoomId { get; set; }
        public TimeSpan StartTime { get; set; }
        public string TechnicianName { get; set; }
        public string RoomName { get; set; }
    }

    internal static class ServiceOperationsRepository
    {
        private static string SqlTime(TimeSpan value) { return value.ToString(@"hh\:mm\:ss"); }
        private static TimeSpan AsTime(object value)
        {
            if (value is TimeSpan) return (TimeSpan)value;
            if (value is DateTime) return ((DateTime)value).TimeOfDay;
            return TimeSpan.Parse(Convert.ToString(value));
        }
        // Clinical screening and automated eligibility were deliberately retired.
        // Qualified nurse support remains enforced when scheduling invasive services.
        public static DataTable PendingPayments()
        {
            return Db.Query(@"SELECT p.payment_id, c.last_name+', '+c.first_name AS client_name,
 a.appointment_id,p.payment_method,p.amount_paid,p.reference_number,p.payment_date,
 u.full_name AS recorded_by
FROM Payments p INNER JOIN Billing b ON b.billing_id=p.billing_id
INNER JOIN Appointments a ON a.appointment_id=b.appointment_id
INNER JOIN Clients c ON c.client_id=a.client_id
INNER JOIN Users u ON u.user_id=p.received_by
WHERE p.verification_status='Pending' ORDER BY p.payment_date,p.payment_id");
        }
        public static void ReviewPayment(int paymentId,bool approve,string reason)
        {
            if(!Session.IsAdmin) throw new InvalidOperationException("Only the administrator can confirm external payment settlement.");
            if(string.IsNullOrWhiteSpace(reason)) throw new InvalidOperationException("Record the confirmation source or reason for rejection.");
            string result=approve?"Verified":"Rejected";
            Db.InTransaction(delegate(SqlConnection c,SqlTransaction t)
            {
                DataTable rows=Db.Query(c,t,@"SELECT payment_id,billing_id,amount_paid,verification_status FROM Payments WITH (UPDLOCK,ROWLOCK)
WHERE payment_id=@id",Db.P("@id",paymentId));
                if(rows.Rows.Count==0 || Db.Get<string>(rows.Rows[0]["verification_status"])!="Pending")
                    throw new InvalidOperationException("The payment is no longer awaiting review.");
                int bill=Db.Get<int>(rows.Rows[0]["billing_id"]);
                if(approve)
                {
                    DataTable balance=Db.Query(c,t,@"SELECT b.total_amount,
                       ISNULL((SELECT SUM(p.amount_paid) FROM Payments p
                         WHERE p.billing_id=b.billing_id AND p.verification_status='Verified'),0) AS received
                       FROM Billing b WITH (UPDLOCK,HOLDLOCK) WHERE b.billing_id=@bill",Db.P("@bill",bill));
                    if(balance.Rows.Count==0) throw new InvalidOperationException("Billing record not found.");
                    decimal due=Db.Get<decimal>(balance.Rows[0]["total_amount"])-Db.Get<decimal>(balance.Rows[0]["received"]);
                    if(Db.Get<decimal>(rows.Rows[0]["amount_paid"])>due+0.005m)
                        throw new InvalidOperationException("Verifying this payment would overpay the invoice. Review any other verified transfers first.");
                }
                Db.Execute(c,t,"UPDATE Payments SET verification_status=@status WHERE payment_id=@id AND verification_status='Pending'",
                    Db.P("@status",result),Db.P("@id",paymentId));
                Db.Execute(c,t,@"INSERT PaymentReviews(payment_id,old_status,new_status,reviewed_by,review_note)
VALUES(@id,'Pending',@status,@user,@reason)",Db.P("@id",paymentId),Db.P("@status",result),
                    Db.P("@user",Session.UserId),Db.P("@reason",reason.Trim()));
                BillingRepository.RefreshBalance(c,t,bill);
            });
            ActivityRepository.Log(Session.UserId,"Review Payment","Billing","Payment #"+paymentId+" => "+result);
        }
        public static int GraceMinutes()
        {
            return Math.Max(0,Math.Min(120,Convert.ToInt32(Db.Scalar("SELECT int_value FROM PostDefensePolicies WHERE policy_key='LateGraceMinutes'"))));
        }
        public static void SetGraceMinutes(int minutes)
        {
            if(!Session.IsAdmin) throw new InvalidOperationException("Only Admin may change late-arrival policy.");
            if(minutes<0 || minutes>120) throw new InvalidOperationException("Grace period must be between 0 and 120 minutes.");
            Db.Execute("UPDATE PostDefensePolicies SET int_value=@n WHERE policy_key='LateGraceMinutes'",Db.P("@n",minutes));
            ActivityRepository.Log(Session.UserId,"Update Grace Period","Settings",minutes+" minutes");
        }
        public static bool HasCheckedIn(int appointmentId)
        {
            if (appointmentId <= 0) return false;
            return Convert.ToInt32(Db.Scalar(@"SELECT COUNT(*) FROM AppointmentAttendance
WHERE appointment_id=@id AND checked_in_at IS NOT NULL AND released_at IS NULL",
                Db.P("@id", appointmentId))) > 0;
        }

        // Check-in is a deliberate staff action. It can happen earlier than the planned
        // starting time on the appointment day, without silently completing any service.
        public static void CheckIn(int appointmentId)
        {
            if (!Session.IsAdmin && !string.Equals(Session.Role, "Staff", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Only signed-in staff or administrators can check in appointments.");
            Db.InTransaction(delegate(SqlConnection c, SqlTransaction t)
            {
                DataTable rows = Db.Query(c,t,@"SELECT appointment_date,status FROM Appointments WITH(UPDLOCK,HOLDLOCK)
WHERE appointment_id=@id",Db.P("@id",appointmentId));
                if (rows.Rows.Count==0) throw new InvalidOperationException("Appointment not found.");
                DataRow a=rows.Rows[0];
                string current=Db.Get<string>(a["status"]);
                if (Db.Get<DateTime>(a["appointment_date"]).Date!=DateTime.Today)
                    throw new InvalidOperationException("Check-in is available only on the appointment date.");
                if (current!="Upcoming" && current!="Ongoing")
                    throw new InvalidOperationException("Only an active upcoming appointment can be checked in.");
                int released=Convert.ToInt32(Db.Scalar(c,t,@"SELECT COUNT(*) FROM AppointmentAttendance
WHERE appointment_id=@id AND released_at IS NOT NULL",Db.P("@id",appointmentId)));
                if (released>0) throw new InvalidOperationException("This reservation was released and cannot be checked in.");
                int present=Convert.ToInt32(Db.Scalar(c,t,@"SELECT COUNT(*) FROM AppointmentAttendance
WHERE appointment_id=@id AND checked_in_at IS NOT NULL",Db.P("@id",appointmentId)));
                if (present>0) throw new InvalidOperationException("This appointment is already checked in.");
                Db.Execute(c,t,@"IF NOT EXISTS(SELECT 1 FROM AppointmentAttendance WITH(UPDLOCK,HOLDLOCK) WHERE appointment_id=@id)
INSERT AppointmentAttendance(appointment_id,checked_in_at,checked_in_by) VALUES(@id,GETDATE(),@user)
ELSE UPDATE AppointmentAttendance SET checked_in_at=GETDATE(),checked_in_by=@user
WHERE appointment_id=@id AND released_at IS NULL",
                    Db.P("@id",appointmentId),Db.P("@user",Session.UserId));
                if (current=="Upcoming")
                {
                    Db.Execute(c,t,"UPDATE Appointments SET status='Ongoing',updated_at=GETDATE() WHERE appointment_id=@id AND status='Upcoming'",Db.P("@id",appointmentId));
                    Db.Execute(c,t,@"INSERT AppointmentHistory(appointment_id,changed_by,change_type,old_status,new_status,reason)
VALUES(@id,@user,'Status Change','Upcoming','Ongoing','Manual check-in by signed-in staff')",
                        Db.P("@id",appointmentId),Db.P("@user",Session.UserId));
                }
            });
            ActivityRepository.Log(Session.UserId,"Check In","Appointments","Appointment #"+appointmentId+" checked in; status In Progress");
        }
        /// <summary>Reservation release is strictly a same-day, post-grace-period admin action.</summary>
        public static bool CanReleaseLateToday(int appointmentId)
        {
            if(!Session.IsAdmin || appointmentId<=0) return false;
            DataRow row=AppointmentRepository.GetById(appointmentId);
            if(row==null || !string.Equals(Db.Get<string>(row["status"]),"Upcoming",StringComparison.OrdinalIgnoreCase)) return false;
            DateTime day=Db.Get<DateTime>(row["appointment_date"]).Date;
            if(day!=DateTime.Today) return false;
            return DateTime.Now>=day.Add(AsTime(row["start_time"])).AddMinutes(GraceMinutes());
        }

        public static void ReleaseLate(int appointmentId,string reason)
        {
            if(!Session.IsAdmin) throw new InvalidOperationException("Only the Admin can release a late client's reserved slot.");
            if(string.IsNullOrWhiteSpace(reason)) throw new InvalidOperationException("Enter the reason and record attempts to contact the client.");
            DataRow a=AppointmentRepository.GetById(appointmentId);
            if(a==null || Db.Get<string>(a["status"])!="Upcoming")
                throw new InvalidOperationException("Only an unstarted upcoming appointment may be released.");
            DateTime day=Db.Get<DateTime>(a["appointment_date"]).Date;
            if(day!=DateTime.Today)
                throw new InvalidOperationException("Late reservation release is available only on the appointment's scheduled date.");
            DateTime scheduled=day.Add(AsTime(a["start_time"]));
            if(DateTime.Now < scheduled.AddMinutes(GraceMinutes()))
                throw new InvalidOperationException("The scheduled arrival time and grace period have not expired yet.");
            Db.InTransaction(delegate(SqlConnection c,SqlTransaction t)
            {
                DataTable current=Db.Query(c,t,@"SELECT appointment_date,start_time,status FROM Appointments WITH(UPDLOCK,HOLDLOCK)
WHERE appointment_id=@id",Db.P("@id",appointmentId));
                if(current.Rows.Count==0 || Db.Get<DateTime>(current.Rows[0]["appointment_date"]).Date!=DateTime.Today ||
                   !string.Equals(Db.Get<string>(current.Rows[0]["status"]),"Upcoming",StringComparison.OrdinalIgnoreCase) ||
                   DateTime.Now<DateTime.Today.Add(AsTime(current.Rows[0]["start_time"])).AddMinutes(GraceMinutes()))
                    throw new InvalidOperationException("The appointment is not eligible for late reservation release today.");
                object checkedIn=Db.Scalar(c,t,"SELECT COUNT(*) FROM AppointmentAttendance WHERE appointment_id=@id AND checked_in_at IS NOT NULL",Db.P("@id",appointmentId));
                if(Convert.ToInt32(checkedIn)>0) throw new InvalidOperationException("The client has already checked in.");
                object completed=Db.Scalar(c,t,"SELECT COUNT(*) FROM AppointmentServices WHERE appointment_id=@id AND status<>'Pending'",Db.P("@id",appointmentId));
                if(Convert.ToInt32(completed)>0) throw new InvalidOperationException("This appointment already has handled service lines.");
                Db.Execute(c,t,@"IF NOT EXISTS(SELECT 1 FROM AppointmentAttendance WHERE appointment_id=@id)
INSERT AppointmentAttendance(appointment_id,released_at,released_by,reason) VALUES(@id,GETDATE(),@user,@reason)
ELSE UPDATE AppointmentAttendance SET released_at=GETDATE(),released_by=@user,reason=@reason WHERE appointment_id=@id",
                    Db.P("@id",appointmentId),Db.P("@user",Session.UserId),Db.P("@reason",reason.Trim()));
                Db.Execute(c,t,"UPDATE Appointments SET status='Rescheduled',updated_at=GETDATE() WHERE appointment_id=@id AND status='Upcoming'",Db.P("@id",appointmentId));
                Db.Execute(c,t,"UPDATE AppointmentRooms SET status='Released' WHERE appointment_id=@id AND status='Reserved'",Db.P("@id",appointmentId));
                Db.Execute(c,t,@"INSERT AppointmentHistory(appointment_id,changed_by,change_type,old_status,new_status,reason)
VALUES(@id,@user,'Status Change','Upcoming','Rescheduled',@reason)",Db.P("@id",appointmentId),Db.P("@user",Session.UserId),
                    Db.P("@reason","Late arrival / reservation released: "+reason.Trim()));
            });
            ActivityRepository.Log(Session.UserId,"Release Late Slot","Appointments","Appointment #"+appointmentId+" - "+reason.Trim());
        }
        public static DataTable GetPendingInstantPayments()
        {
            return Db.Query(@"SELECT v.visit_id,c.last_name+', '+c.first_name AS client_name,
 s.service_name,v.price,v.payment_method,v.reference_number,v.requested_at,
 u.full_name AS recorded_by
FROM InstantServiceVisits v
JOIN Clients c ON c.client_id=v.client_id
JOIN Services s ON s.service_id=v.service_id
JOIN Users u ON u.user_id=v.recorded_by
WHERE v.verification_status='Pending' AND v.status='Pending Payment'
ORDER BY v.requested_at,v.visit_id");
        }

        public static DataTable GetInstantVisits()
        {
            return Db.Query(@"SELECT TOP 150 v.visit_id,c.last_name+', '+c.first_name AS client_name,
 s.service_name, u.full_name AS technician,r.room_name,v.price,v.planned_start,v.planned_end,
 v.status,v.payment_method,v.verification_status
FROM InstantServiceVisits v INNER JOIN Clients c ON c.client_id=v.client_id
INNER JOIN Services s ON s.service_id=v.service_id
INNER JOIN Users u ON u.user_id=v.technician_id INNER JOIN Rooms r ON r.room_id=v.room_id
WHERE v.planned_start>=CONVERT(date,GETDATE()) AND v.planned_start<DATEADD(day,1,CONVERT(date,GETDATE()))
ORDER BY v.visit_id DESC");
        }
        /// <summary>
        /// Scheduling's walk-in tab needs all visits for its selected date, not just
        /// the TOP 150 current-day rows used by the separate instant-visit desk.
        /// Keep the booking and walk-in ledgers independent.
        /// </summary>
        public static DataTable GetInstantVisitsForScheduling()
        {
            return Db.Query(@"SELECT v.visit_id,v.batch_id,v.planned_start,v.planned_end,
 v.status,v.payment_method,v.verification_status,v.price,
 c.last_name+', '+c.first_name AS client_name,
 s.service_name,u.full_name AS technician,r.room_name
FROM InstantServiceVisits v
INNER JOIN Clients c ON c.client_id=v.client_id
INNER JOIN Services s ON s.service_id=v.service_id
INNER JOIN Users u ON u.user_id=v.technician_id
INNER JOIN Rooms r ON r.room_id=v.room_id
ORDER BY CASE WHEN v.status='In Progress' THEN 0 ELSE 1 END,
         v.requested_at ASC, v.visit_id ASC");
        }

        public static DataTable GetInstantVisitsForScheduling(DateTime day)
        {
            return Db.Query(@"SELECT v.visit_id,v.batch_id,v.planned_start,v.planned_end,
 v.status,v.payment_method,v.verification_status,v.price,
 c.last_name+', '+c.first_name AS client_name,
 s.service_name,u.full_name AS technician,r.room_name
FROM InstantServiceVisits v
INNER JOIN Clients c ON c.client_id=v.client_id
INNER JOIN Services s ON s.service_id=v.service_id
INNER JOIN Users u ON u.user_id=v.technician_id
INNER JOIN Rooms r ON r.room_id=v.room_id
WHERE v.planned_start>=@day AND v.planned_start<DATEADD(day,1,@day)
ORDER BY CASE WHEN v.status='In Progress' THEN 0 ELSE 1 END,
         v.requested_at ASC, v.visit_id ASC", Db.P("@day",day.Date));
        }

        public static DataTable GetActiveStaff()
        {
            return Db.Query("SELECT user_id,full_name AS display_name,specialty FROM Users WHERE status='Active' AND is_technician=1 ORDER BY full_name");
        }
        public static DataTable GetActiveNurses()
        { return UserRepository.GetActiveStaffBySpecialty("Nurse"); }
        public static DataTable GetActiveRooms(int serviceId)
        {
            return Db.Query(@"SELECT r.room_id,r.room_name AS display_name,r.capacity
FROM Rooms r INNER JOIN RoomServiceCategories rc ON rc.room_id=r.room_id
INNER JOIN Services s ON s.category_id=rc.category_id
WHERE s.service_id=@service AND r.status='Available'
AND (NOT EXISTS(SELECT 1 FROM ServiceRoomAssignments WHERE service_id=@service)
     OR EXISTS(SELECT 1 FROM ServiceRoomAssignments x WHERE x.service_id=@service AND x.room_id=r.room_id))
ORDER BY r.room_name",Db.P("@service",serviceId));
        }
        private static bool IsMassage(DataRow service)
        { return Db.Get<string>(service["category_name"],"").StartsWith("Massage",StringComparison.OrdinalIgnoreCase); }
        private static void ValidateInstantSlot(SqlConnection c,SqlTransaction t,int clientId,int serviceId,int technicianId,int assistantNurseId,int roomId,DateTime start,DateTime end,int excludeVisit,Guid? excludeBatch = null)
        {
            DataRow service=ServiceRepository.GetById(serviceId);
            if(service==null || Db.Get<string>(service["status"])!="Active") throw new InvalidOperationException("Select an active service.");
            DataRow client=ClientRepository.GetById(clientId);
            if(client==null || Db.Get<string>(client["status"])!="Active") throw new InvalidOperationException("Choose an active client.");
            TimeSpan opening=IsMassage(service)?AppointmentRepository.MassageOpening:AppointmentRepository.AestheticOpening;
            TimeSpan closing=IsMassage(service)?AppointmentRepository.MassageClosing:AppointmentRepository.AestheticClosing;
            if(start.TimeOfDay<opening || end.TimeOfDay>closing || start.Date!=end.Date)
                throw new InvalidOperationException("This service must finish before its department closes (8 PM aesthetics / 10 PM massage).");
            object qualified=Db.Scalar(c,t,@"SELECT COUNT(*) FROM Users
WHERE user_id=@tech AND status='Active' AND is_technician=1
AND (specialty=@need OR EXISTS
 (SELECT 1 FROM StaffSpecialties spec WHERE spec.user_id=Users.user_id AND spec.specialty=@need))",
                Db.P("@tech",technicianId),Db.P("@need",UserRepository.RequiredSpecialtyForCategory(
                    Db.Get<string>(service["category_name"]))));
            if(Convert.ToInt32(qualified)==0) throw new InvalidOperationException("Technician must be active and qualified for the selected service.");
            if(AppointmentRepository.ServiceRequiresNurseAssistant(serviceId))
            {
                if(assistantNurseId<=0 || assistantNurseId==technicianId)
                    throw new InvalidOperationException("This treatment requires a separate Nurse assistant.");
                int nurses=Convert.ToInt32(Db.Scalar(c,t,@"SELECT COUNT(*) FROM Users u WHERE u.user_id=@nurse
                 AND u.is_technician=1 AND u.status='Active' AND (u.specialty='Nurse' OR EXISTS
                   (SELECT 1 FROM StaffSpecialties sp WHERE sp.user_id=u.user_id AND sp.specialty='Nurse'))",
                   Db.P("@nurse",assistantNurseId)));
                if(nurses==0)throw new InvalidOperationException("Select an active Nurse assistant for this service.");
                object nurseBusy=Db.Scalar(c,t,@"SELECT COUNT(*) FROM AppointmentStaff ast
                JOIN AppointmentServices x ON x.appointment_service_id=ast.appointment_service_id
                JOIN Appointments a ON a.appointment_id=x.appointment_id
                WHERE ast.user_id=@nurse AND ast.status='Assigned' AND x.status='Pending'
                AND EXISTS(SELECT 1 FROM AppointmentRooms ar WHERE ar.appointment_service_id=x.appointment_service_id AND ar.status<>'Released')
                AND a.status IN ('Upcoming','Ongoing','Rescheduled') AND ISNULL(x.service_date,a.appointment_date)=@day
                AND ISNULL(x.scheduled_start_time,a.start_time)<CAST(@endtime AS time)
                AND ISNULL(x.scheduled_end_time,a.end_time)>CAST(@starttime AS time)",
                   Db.P("@nurse",assistantNurseId),Db.P("@day",start.Date),Db.P("@endtime",SqlTime(end.TimeOfDay)),
                   Db.P("@starttime",SqlTime(start.TimeOfDay)));
                if(Convert.ToInt32(nurseBusy)>0)throw new InvalidOperationException("The Nurse assistant is already reserved for an appointment.");
                nurseBusy=Db.Scalar(c,t,@"SELECT COUNT(*) FROM InstantServiceVisits
WHERE visit_id<>@exclude AND status='In Progress' AND planned_start<@end AND planned_end>@start
AND (@batch IS NULL OR batch_id IS NULL OR batch_id<>@batch)
AND (technician_id=@nurse OR assistant_nurse_id=@nurse)",Db.P("@exclude",excludeVisit),
 Db.P("@start",start),Db.P("@end",end),Db.P("@nurse",assistantNurseId),
 Db.P("@batch",excludeBatch.HasValue?(object)excludeBatch.Value:null));
                if(Convert.ToInt32(nurseBusy)>0)throw new InvalidOperationException("The Nurse assistant is occupied by a walk-in.");
            }
            object configured=Db.Scalar(c,t,@"SELECT COUNT(*) FROM Rooms r JOIN RoomServiceCategories rc ON rc.room_id=r.room_id
 WHERE r.room_id=@room AND r.status='Available' AND rc.category_id=@category
 AND (NOT EXISTS(SELECT 1 FROM ServiceRoomAssignments WHERE service_id=@service)
      OR EXISTS(SELECT 1 FROM ServiceRoomAssignments x WHERE x.service_id=@service AND x.room_id=@room))",
                Db.P("@room",roomId),Db.P("@category",Db.Get<int>(service["category_id"])),
                Db.P("@service",serviceId));
            if(Convert.ToInt32(configured)==0) throw new InvalidOperationException("Room is not configured for this service.");
            int capacity=Convert.ToInt32(Db.Scalar(c,t,"SELECT capacity FROM Rooms WHERE room_id=@id",Db.P("@id",roomId)));
            object held=Db.Scalar(c,t,@"SELECT COUNT(DISTINCT x.appointment_service_id)
FROM AppointmentRooms ar JOIN AppointmentServices x ON x.appointment_service_id=ar.appointment_service_id
JOIN Appointments a ON a.appointment_id=x.appointment_id
WHERE ar.room_id=@room AND ar.status<>'Released' AND x.status='Pending'
AND a.status IN ('Upcoming','Ongoing','Rescheduled')
AND ISNULL(x.service_date,a.appointment_date)=@date
AND ISNULL(x.scheduled_start_time,a.start_time)<CAST(@end AS time)
AND ISNULL(x.scheduled_end_time,a.end_time)>CAST(@start AS time)",Db.P("@room",roomId),Db.P("@date",start.Date),
Db.P("@start",SqlTime(start.TimeOfDay)),Db.P("@end",SqlTime(end.TimeOfDay)));
            object used=Db.Scalar(c,t,@"SELECT COUNT(*) FROM InstantServiceVisits WITH(UPDLOCK,HOLDLOCK)
WHERE visit_id<>@exclude AND room_id=@room AND status IN ('In Progress','Pending Payment')
AND (status='In Progress' OR requested_at>DATEADD(MINUTE,-15,GETDATE()))
AND planned_start<@end AND planned_end>@start
AND (@batch IS NULL OR batch_id IS NULL OR batch_id<>@batch)",
Db.P("@exclude",excludeVisit),Db.P("@room",roomId),Db.P("@start",start),Db.P("@end",end),
Db.P("@batch",excludeBatch.HasValue?(object)excludeBatch.Value:null));
            if(Convert.ToInt32(held)+Convert.ToInt32(used)>=Math.Max(1,capacity))
               throw new InvalidOperationException("The room is at its permitted capacity. Choose another room or wait for early completion.");
            object otherVisit=Db.Scalar(c,t,@"SELECT COUNT(*) FROM InstantServiceVisits WITH(UPDLOCK,HOLDLOCK)
WHERE visit_id<>@exclude AND status IN ('In Progress','Pending Payment')
AND (status='In Progress' OR requested_at>DATEADD(MINUTE,-15,GETDATE()))
AND planned_start<@end AND planned_end>@start
AND (@batch IS NULL OR batch_id IS NULL OR batch_id<>@batch)
AND (technician_id IN (@tech,@nurse) OR assistant_nurse_id IN (@tech,@nurse) OR client_id=@client)",
                Db.P("@exclude",excludeVisit),Db.P("@end",end),Db.P("@start",start),Db.P("@room",roomId),Db.P("@tech",technicianId),Db.P("@nurse",assistantNurseId),Db.P("@client",clientId),
                Db.P("@batch",excludeBatch.HasValue?(object)excludeBatch.Value:null));
            if(Convert.ToInt32(otherVisit)>0) throw new InvalidOperationException("This room, technician or client already has an overlapping walk-in service.");
            object otherAppointment=Db.Scalar(c,t,@"SELECT COUNT(*) FROM AppointmentServices x
JOIN Appointments a ON a.appointment_id=x.appointment_id
LEFT JOIN AppointmentStaff ast ON ast.appointment_service_id=x.appointment_service_id AND ast.status='Assigned'
LEFT JOIN AppointmentRooms ar ON ar.appointment_service_id=x.appointment_service_id AND ar.status<>'Released'
WHERE x.status='Pending' AND a.status IN ('Upcoming','Ongoing','Rescheduled')
AND EXISTS(SELECT 1 FROM AppointmentRooms active_room
           WHERE active_room.appointment_service_id=x.appointment_service_id AND active_room.status<>'Released')
AND ISNULL(x.service_date,a.appointment_date)=@day
AND ISNULL(x.scheduled_start_time,a.start_time)<CAST(@endtime AS time)
AND ISNULL(x.scheduled_end_time,a.end_time)>CAST(@starttime AS time)
AND (ast.user_id=@tech OR a.client_id=@client)",
                Db.P("@day",start.Date),Db.P("@endtime",SqlTime(end.TimeOfDay)),Db.P("@starttime",SqlTime(start.TimeOfDay)),
                Db.P("@tech",technicianId),Db.P("@room",roomId),Db.P("@client",clientId));
            if(Convert.ToInt32(otherAppointment)>0) throw new InvalidOperationException("A confirmed appointment occupies this room, technician or client. Check in or release a late booking before assigning the walk-in.");
        }
        // Keep the original one-line entry point available to older callers.
        public static int StartInstantVisit(int clientId, int serviceId, int technicianId,
            int assistantNurseId, int roomId, TimeSpan chosenStart, string method, string reference)
        {
            return StartInstantVisits(clientId, new List<InstantServiceLine> {
                new InstantServiceLine { ServiceId=serviceId, TechnicianId=technicianId,
                    NurseId=assistantNurseId, RoomId=roomId, StartTime=chosenStart }
            }, method, reference);
        }

        /// <summary>
        /// Saves 1–3 treatment lines in a single SQL transaction. Each line independently
        /// checks practitioner, client, nurse, and room conflicts against BOTH existing
        /// appointments and instant visits; earlier lines in this batch are visible to
        /// later validations in the same transaction.
        /// </summary>
        public static int StartInstantVisits(int clientId, IList<InstantServiceLine> lines,
            string method, string reference)
        {
            if (!Session.IsLoggedIn) throw new InvalidOperationException("Sign in first.");
            if (lines == null || lines.Count < 1 || lines.Count > 3)
                throw new InvalidOperationException("Select one, two, or three services.");
            if (method != "Cash" && method != "E-Wallet" && method != "Bank Transfer")
                throw new InvalidOperationException("Select a payment method.");
            if (method != "Cash" && string.IsNullOrWhiteSpace(reference))
                throw new InvalidOperationException("Enter the transfer reference to record the payment.");
            if (method != "Cash" && !Validators.IsValidReference(reference))
                throw new InvalidOperationException("Enter a valid electronic payment reference.");
            if (clientId <= 0) throw new InvalidOperationException("Choose a client.");
            Guid groupId = Guid.NewGuid();
            int firstId = 0;
            Db.InTransaction(delegate(SqlConnection c, SqlTransaction t)
            {
                foreach (InstantServiceLine line in lines)
                {
                    if (line == null || line.ServiceId <= 0 || line.TechnicianId <= 0 || line.RoomId <= 0)
                        throw new InvalidOperationException("Complete the service, technician, and room for every selected service.");
                    if (line.StartTime < TimeSpan.Zero || line.StartTime >= TimeSpan.FromDays(1))
                        throw new InvalidOperationException("Select a valid time today.");
                    DataRow service = ServiceRepository.GetById(line.ServiceId);
                    if (service == null) throw new InvalidOperationException("A selected service is no longer available.");
                    int duration = Db.Get<int>(service["duration_minutes"], 30);
                    if (duration < 5 || duration > 600) throw new InvalidOperationException("Service duration must be 5–600 minutes.");
                    DateTime start = DateTime.Today.Add(new TimeSpan(line.StartTime.Hours, line.StartTime.Minutes, 0));
                    if (start < DateTime.Now.AddMinutes(-2))
                        throw new InvalidOperationException("The selected service time has passed. Choose a later time today.");
                    DateTime end = start.AddMinutes(duration);
                    ValidateInstantSlot(c, t, clientId, line.ServiceId, line.TechnicianId,
                        line.NurseId, line.RoomId, start, end, 0);
                    bool cash = method == "Cash";
                    int id = Convert.ToInt32(Db.Scalar(c, t, @"INSERT InstantServiceVisits
(client_id,service_id,technician_id,assistant_nurse_id,room_id,started_at,planned_start,planned_end,status,price,
 payment_method,reference_number,verification_status,recorded_by,verified_by,verified_at,batch_id)
VALUES(@client,@service,@tech,@nurse,@room,@started,@start,@end,@status,@price,@method,@ref,@verification,@user,@user,GETDATE(),@batch);
SELECT CAST(SCOPE_IDENTITY() AS int)",Db.P("@client",clientId),Db.P("@service",line.ServiceId),Db.P("@tech",line.TechnicianId),
 Db.P("@room",line.RoomId),Db.P("@nurse",line.NurseId>0?(object)line.NurseId:null),
 Db.P("@started",start),Db.P("@start",start),Db.P("@end",end),
 Db.P("@status","In Progress"),Db.P("@price",Db.Get<decimal>(service["price"])),
 Db.P("@method",method),Db.P("@ref",reference),Db.P("@verification","Verified"),
 Db.P("@user",Session.UserId),Db.P("@batch",groupId)));
                    if (firstId == 0) firstId = id;
                    Db.Execute(c,t,"INSERT InstantVisitEvents(visit_id,event_type,user_id,note) VALUES(@id,@type,@user,@note)",
                        Db.P("@id",id),Db.P("@type","Started"),
                        Db.P("@user",Session.UserId), Db.P("@note",cash?"Cash received":"Electronic reference recorded by signed-in cashier"));
                }
            });
            ActivityRepository.Log(Session.UserId, "Instant Service", "Billing",
                "Instant service group " + groupId + " — " + lines.Count + " service lines.");
            return firstId;
        }

        public static void ReviewInstantPayment(int visitId, bool approve, string note)
        {
            if (!Session.IsAdmin) throw new InvalidOperationException("Administrator approval required.");
            if (string.IsNullOrWhiteSpace(note)) throw new InvalidOperationException("Record independent bank/E-Wallet evidence or a rejection reason.");
            int count = 0;
            Db.InTransaction(delegate(SqlConnection c, SqlTransaction t)
            {
                DataTable first = Db.Query(c,t,
                    "SELECT batch_id FROM InstantServiceVisits WITH(UPDLOCK,HOLDLOCK) WHERE visit_id=@id",
                    Db.P("@id",visitId));
                if (first.Rows.Count == 0) throw new InvalidOperationException("Instant transaction was not found.");
                Guid? batch = first.Rows[0]["batch_id"] == DBNull.Value
                    ? (Guid?)null : (Guid)first.Rows[0]["batch_id"];
                DataTable lines = Db.Query(c,t,@"SELECT * FROM InstantServiceVisits WITH(UPDLOCK,HOLDLOCK)
WHERE visit_id=@id OR (@batch IS NOT NULL AND batch_id=@batch)
ORDER BY planned_start,visit_id", Db.P("@id",visitId),
                    Db.P("@batch",batch.HasValue?(object)batch.Value:null));
                if (lines.Rows.Count == 0) throw new InvalidOperationException("Instant transaction was not found.");
                foreach (DataRow r in lines.Rows)
                {
                    if (Db.Get<string>(r["verification_status"]) != "Pending" ||
                        Db.Get<string>(r["status"]) != "Pending Payment")
                        throw new InvalidOperationException("This transaction has already been reviewed or modified.");
                }
                DateTime next = DateTime.Now;
                foreach (DataRow r in lines.Rows)
                {
                    int lineId = Db.Get<int>(r["visit_id"]);
                    if (approve)
                    {
                        DataRow service = ServiceRepository.GetById(Db.Get<int>(r["service_id"]));
                        if (service == null) throw new InvalidOperationException("Selected service no longer exists.");
                        DateTime startTime = Db.Get<DateTime>(r["planned_start"]);
                        if (startTime < next) startTime = next;
                        DateTime endTime = startTime.AddMinutes(Db.Get<int>(service["duration_minutes"],30));
                        ValidateInstantSlot(c,t,Db.Get<int>(r["client_id"]),Db.Get<int>(r["service_id"]),
                            Db.Get<int>(r["technician_id"]),Db.Get<int>(r["assistant_nurse_id"]),
                            Db.Get<int>(r["room_id"]),startTime,endTime,lineId,batch);
                        Db.Execute(c,t,@"UPDATE InstantServiceVisits SET verification_status='Verified',
verified_by=@user,verified_at=GETDATE(),status='In Progress',started_at=@start,
planned_start=@start,planned_end=@end WHERE visit_id=@id",
                            Db.P("@user",Session.UserId),Db.P("@start",startTime),Db.P("@end",endTime),Db.P("@id",lineId));
                        next = endTime;
                    }
                    else
                    {
                        Db.Execute(c,t,@"UPDATE InstantServiceVisits SET verification_status='Rejected',
verified_by=@user,verified_at=GETDATE(),status='Cancelled' WHERE visit_id=@id",
                            Db.P("@user",Session.UserId),Db.P("@id",lineId));
                    }
                    Db.Execute(c,t,"INSERT InstantVisitEvents(visit_id,event_type,user_id,note) VALUES(@id,@event,@user,@note)",
                        Db.P("@id",lineId),Db.P("@event",approve?"Transfer Verified":"Transfer Rejected"),
                        Db.P("@user",Session.UserId),Db.P("@note",note.Trim()));
                    count++;
                }
            });
            ActivityRepository.Log(Session.UserId,"Review Instant Payment","Billing",
                "Instant transaction #"+visitId+" ("+count+" lines): "+(approve?"verified":"rejected"));
        }
        public static void CompleteInstantVisit(int visitId)
        {
            if(!Session.IsLoggedIn) throw new InvalidOperationException("Sign in to complete a service.");
            int changed=Db.Execute(@"UPDATE InstantServiceVisits SET status='Completed',actual_completed_at=GETDATE()
WHERE visit_id=@id AND status='In Progress' AND verification_status='Verified' AND started_at<=GETDATE()",
              Db.P("@id",visitId));
            if(changed!=1) throw new InvalidOperationException("Only started and verified visits can be completed.");
            Db.Execute("INSERT InstantVisitEvents(visit_id,event_type,user_id,note) VALUES(@id,'Completed',@user,'Manual service completion')",
                Db.P("@id",visitId),Db.P("@user",Session.UserId));
            ActivityRepository.Log(Session.UserId,"Complete Walk-in","Services","Visit #"+visitId);
        }
        public static DataRow GetInstantReceipt(int visitId)
        {
            DataTable t=Db.Query(@"SELECT v.visit_id,v.price,v.payment_method,v.reference_number,v.verification_status,
 v.planned_start,v.status,s.service_name,c.first_name,c.last_name,u.full_name AS recorded_by,
 t.full_name AS technician
FROM InstantServiceVisits v INNER JOIN Clients c ON c.client_id=v.client_id
INNER JOIN Services s ON s.service_id=v.service_id
INNER JOIN Users u ON u.user_id=v.recorded_by
INNER JOIN Users t ON t.user_id=v.technician_id WHERE v.visit_id=@id",Db.P("@id",visitId));
            return t.Rows.Count>0?t.Rows[0]:null;
        }
        public static DataTable GetInstantReceiptItems(int visitId)
        {
            return Db.Query(@"SELECT v.visit_id,v.batch_id,v.price,v.payment_method,v.reference_number,
 v.verification_status,v.planned_start,v.planned_end,v.status,s.service_name,c.first_name,c.last_name,
 u.full_name AS recorded_by,t.full_name AS technician
FROM InstantServiceVisits v
JOIN Clients c ON c.client_id=v.client_id
JOIN Services s ON s.service_id=v.service_id
JOIN Users u ON u.user_id=v.recorded_by
JOIN Users t ON t.user_id=v.technician_id
WHERE v.visit_id=@id OR (v.batch_id IS NOT NULL AND v.batch_id=(SELECT batch_id FROM InstantServiceVisits WHERE visit_id=@id))
ORDER BY v.planned_start,v.visit_id", Db.P("@id",visitId));
        }

        public static void RescheduleService(int lineId,DateTime newDate,TimeSpan newTime,string reason)
        {
            RescheduleServices(new List<int>{lineId},newDate,newTime,reason);
        }

        /// <summary>
        /// Moves one or more unused lines in ONE transaction. When several services are
        /// selected, they are scheduled consecutively starting from newTime. No second
        /// billing entry is created, and each line receives its own audited history.
        /// </summary>
        public static void RescheduleServices(IList<int> lineIds,DateTime newDate,TimeSpan newTime,string reason)
        {
            if(!Session.IsAdmin) throw new InvalidOperationException("Only an administrator may reschedule booked services.");
            if(lineIds==null || lineIds.Count==0) throw new InvalidOperationException("Select one or more unused services.");
            if(string.IsNullOrWhiteSpace(reason)) throw new InvalidOperationException("A valid reason is required for rescheduling.");
            if(newDate.Date<DateTime.Today || (newDate.Date==DateTime.Today && newTime<=DateTime.Now.TimeOfDay))
                throw new InvalidOperationException("Choose a future date and starting time.");
            HashSet<int> unique=new HashSet<int>(lineIds);
            if(unique.Count!=lineIds.Count || unique.Contains(0))
                throw new InvalidOperationException("The selected service list contains an invalid or duplicate entry.");
            Db.InTransaction(delegate(SqlConnection c,SqlTransaction t)
            {
                TimeSpan cursor=newTime;
                int parent=0;
                foreach(int lineId in lineIds)
                    cursor=RescheduleServiceLine(c,t,lineId,newDate,cursor,reason,ref parent);
            });
            foreach(int lineId in lineIds)
                ActivityRepository.Log(Session.UserId,"Partial Reschedule","Appointments",
                    "Service line #"+lineId+" moved to "+newDate.ToShortDateString()+"; reason: "+reason.Trim());
        }

        private static TimeSpan RescheduleServiceLine(SqlConnection c,SqlTransaction t,int lineId,
            DateTime newDate,TimeSpan newTime,string reason,ref int parent)
        {
                DataTable rows=Db.Query(c,t,@"SELECT x.appointment_service_id,x.appointment_id,x.service_id,x.status,
 a.status AS appointment_status,a.appointment_date,a.start_time,a.end_time,a.client_id,
 ISNULL(x.service_date,a.appointment_date) AS old_date,
 ISNULL(x.scheduled_start_time,a.start_time) AS old_start,
 ISNULL(x.scheduled_end_time,a.end_time) AS old_end,
 s.duration_minutes,s.category_id
FROM AppointmentServices x WITH (UPDLOCK) INNER JOIN Appointments a ON a.appointment_id=x.appointment_id
INNER JOIN Services s ON s.service_id=x.service_id WHERE x.appointment_service_id=@id",
                  Db.P("@id",lineId));
                if(rows.Rows.Count==0) throw new InvalidOperationException("Service line not found.");
                DataRow row=rows.Rows[0];
                int currentParent=Db.Get<int>(row["appointment_id"]);
                if(parent>0 && currentParent!=parent)
                    throw new InvalidOperationException("All selected services must belong to the same booking.");
                parent=currentParent;
                if(Db.Get<string>(row["status"])!="Pending") throw new InvalidOperationException("Only an unused service can be rescheduled.");
                string appointmentStatus=Db.Get<string>(row["appointment_status"]);
                if(appointmentStatus=="Cancelled" || appointmentStatus=="No Show") throw new InvalidOperationException("This appointment is closed.");
                DateTime oldDate=Db.Get<DateTime>(row["old_date"]);
                int duration=Db.Get<int>(row["duration_minutes"],30);
                TimeSpan newEnd=newTime.Add(TimeSpan.FromMinutes(duration));
                DataRow service=ServiceRepository.GetById(Db.Get<int>(row["service_id"]));
                bool massage=IsMassage(service);
                if(newTime<(massage?AppointmentRepository.MassageOpening:AppointmentRepository.AestheticOpening) ||
                  newEnd>(massage?AppointmentRepository.MassageClosing:AppointmentRepository.AestheticClosing))
                    throw new InvalidOperationException("Service cannot extend past 8 PM for aesthetics or 10 PM for massage.");
                int appointmentId=Db.Get<int>(row["appointment_id"]);
                int clientId=Db.Get<int>(row["client_id"]);
                int tech=Convert.ToInt32(Db.Scalar(c,t,@"SELECT TOP 1 ast.user_id FROM AppointmentStaff ast
WHERE ast.appointment_service_id=@id AND ast.status='Assigned' ORDER BY ast.appointment_staff_id",Db.P("@id",lineId)));
                int room=Convert.ToInt32(Db.Scalar(c,t,@"SELECT TOP 1 ar.room_id FROM AppointmentRooms ar
WHERE ar.appointment_service_id=@id ORDER BY ar.appointment_room_id",Db.P("@id",lineId)));
                if(tech<=0 || room<=0) throw new InvalidOperationException("Assigned technician and room are required.");
                // Current service is excluded, while other services of the same appointment remain protected.
                object occupied=Db.Scalar(c,t,@"SELECT COUNT(*) FROM AppointmentServices x
JOIN Appointments a ON a.appointment_id=x.appointment_id
LEFT JOIN AppointmentStaff ast ON ast.appointment_service_id=x.appointment_service_id AND ast.status='Assigned'
LEFT JOIN AppointmentRooms ar ON ar.appointment_service_id=x.appointment_service_id AND ar.status<>'Released'
WHERE x.appointment_service_id<>@line AND x.status='Pending' AND a.status IN ('Upcoming','Ongoing','Rescheduled')
AND EXISTS(SELECT 1 FROM AppointmentRooms live
           WHERE live.appointment_service_id=x.appointment_service_id AND live.status<>'Released')
AND ISNULL(x.service_date,a.appointment_date)=@day
AND ISNULL(x.scheduled_start_time,a.start_time)<CAST(@newend AS time)
AND ISNULL(x.scheduled_end_time,a.end_time)>CAST(@newstart AS time)
AND (ast.user_id IN (SELECT a_staff.user_id FROM AppointmentStaff a_staff WHERE a_staff.appointment_service_id=@line AND a_staff.status='Assigned') OR ar.room_id=@room OR a.client_id=@client)",
 Db.P("@line",lineId),Db.P("@day",newDate.Date),Db.P("@newstart",SqlTime(newTime)),Db.P("@newend",SqlTime(newEnd)),
 Db.P("@tech",tech),Db.P("@room",room),Db.P("@client",clientId));
                if(Convert.ToInt32(occupied)>0) throw new InvalidOperationException("Client, staff or room has a conflicting appointment at the requested time.");
                occupied=Db.Scalar(c,t,@"SELECT COUNT(*) FROM InstantServiceVisits WHERE status='In Progress'
AND planned_start < @end AND planned_end > @start AND (technician_id IN (SELECT user_id FROM AppointmentStaff WHERE appointment_service_id=@line AND status='Assigned') OR assistant_nurse_id IN (SELECT user_id FROM AppointmentStaff WHERE appointment_service_id=@line AND status='Assigned') OR room_id=@room OR client_id=@client)",
 Db.P("@start",newDate.Date.Add(newTime)),Db.P("@end",newDate.Date.Add(newEnd)),
 Db.P("@tech",tech),Db.P("@room",room),Db.P("@client",clientId));
                if(Convert.ToInt32(occupied)>0) throw new InvalidOperationException("An instant walk-in uses this staff, room or client during the proposed time.");
                Db.Execute(c,t,@"UPDATE AppointmentServices SET service_date=@day,
scheduled_start_time=CAST(@start AS time),scheduled_end_time=CAST(@end AS time)
WHERE appointment_service_id=@line AND status='Pending'",Db.P("@day",newDate.Date),
 Db.P("@start",SqlTime(newTime)),Db.P("@end",SqlTime(newEnd)),Db.P("@line",lineId));
                Db.Execute(c,t,"UPDATE AppointmentRooms SET status='Reserved' WHERE appointment_service_id=@line",
                  Db.P("@line",lineId));
                Db.Execute(c,t,@"INSERT ServiceRescheduleHistory
(appointment_service_id,appointment_id,old_date,old_start,new_date,new_start,reason,authorized_by)
VALUES(@line,@appt,@old,@oldtime,@new,@newtime,@reason,@user)",Db.P("@line",lineId),Db.P("@appt",appointmentId),
 Db.P("@old",oldDate.Date),Db.P("@oldtime",SqlTime(AsTime(row["old_start"]))),Db.P("@new",newDate.Date),
 Db.P("@newtime",SqlTime(newTime)),Db.P("@reason",reason.Trim()),Db.P("@user",Session.UserId));
                return newEnd;
        }

    }
}
