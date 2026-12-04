using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;

namespace LittleEreseSystemV3.Forms
{
    /// <summary>
    /// Explicit service selection for appointment-level actions. No-show selects ONE
    /// eligible line; admin rescheduling can select several unused lines. This dialog
    /// only collects choices: repositories enforce time, permission and audit rules.
    /// </summary>
    internal static class AppointmentServicePicker
    {
        private sealed class Choice
        {
            public int Id;
            public string Description;
            public override string ToString() { return Description; }
        }

        private static Form NewDialog(string heading, int height)
        {
            return new Form
            {
                Text = heading,
                ClientSize = new Size(635, height),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = Color.FromArgb(252, 248, 242),
                Font = new Font("Segoe UI", 10F)
            };
        }

        private static Label AddHeader(Form dialog, string title, string explanation)
        {
            Panel header = new Panel { Left = 0, Top = 0, Width = 635, Height = 85,
                BackColor = Color.FromArgb(88, 62, 40) };
            header.Controls.Add(new Label { Text = title, Left = 22, Top = 15, Width = 580,
                Height = 29, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 14F) });
            header.Controls.Add(new Label { Text = explanation, Left = 22, Top = 48, Width = 580,
                Height = 29, ForeColor = Color.FromArgb(240, 223, 200), Font = new Font("Segoe UI", 9F) });
            dialog.Controls.Add(header);
            return new Label { Left = 22, Top = 94, Width = 580, Height = 23,
                Text = "Booked services", ForeColor = Color.FromArgb(88, 62, 40),
                Font = new Font("Segoe UI Semibold", 10F) };
        }

        private static Button Action(string text, int left, int top)
        {
            Button b = new Button { Text = text, Left = left, Top = top, Width = 174,
                Height = 39, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(156, 113, 48),
                ForeColor = Color.White, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderColor = Color.FromArgb(125, 88, 39);
            return b;
        }

        public static bool PickNoShow(IWin32Window owner, DataTable lines, int graceMinutes,
            out int selectedId, out string selectedName)
        {
            selectedId = 0;
            selectedName = null;
            List<Choice> available = new List<Choice>();
            foreach (DataRow r in lines.Rows)
            {
                if (!string.Equals(Db.Get<string>(r["stored_status"]), "Pending", StringComparison.OrdinalIgnoreCase)) continue;
                DateTime date = Db.Get<DateTime>(r["appointment_date"]).Date;
                TimeSpan start = r["scheduled_start_time"] == DBNull.Value ? TimeSpan.Zero : (TimeSpan)r["scheduled_start_time"];
                if (start <= TimeSpan.Zero || DateTime.Now < date.Add(start).AddMinutes(graceMinutes)) continue;
                available.Add(new Choice { Id = Db.Get<int>(r["appointment_service_id"]),
                    Description = Db.Get<string>(r["service_name"]) + "     " + date.ToString("MMM dd, yyyy") +
                        " · " + DateTime.Today.Add(start).ToString("h:mm tt") });
            }
            if (available.Count == 0) return false;
            using (Form dialog = NewDialog("Mark Booked Service as No Show", 364))
            {
                dialog.Controls.Add(AddHeader(dialog, "Which service was missed?",
                    "Only eligible services appear after their starting time and grace period."));
                ListBox list = new ListBox { Left = 22, Top = 121, Width = 590, Height = 158,
                    Font = new Font("Segoe UI", 10F), BorderStyle = BorderStyle.FixedSingle,
                    IntegralHeight = false };
                foreach (Choice c in available) list.Items.Add(c);
                if (list.Items.Count > 0) list.SelectedIndex = 0;
                dialog.Controls.Add(list);
                Button cancel = Action("Cancel", 254, 302);
                cancel.BackColor = Color.FromArgb(252, 248, 242);
                cancel.ForeColor = Color.FromArgb(88, 62, 40);
                cancel.DialogResult = DialogResult.Cancel;
                Button proceed = Action("Continue", 438, 302);
                proceed.Click += delegate
                {
                    if (list.SelectedItem == null) { MessageBox.Show("Choose a service first."); return; }
                    dialog.DialogResult = DialogResult.OK;
                    dialog.Close();
                };
                dialog.Controls.Add(cancel); dialog.Controls.Add(proceed);
                dialog.CancelButton = cancel;
                if (dialog.ShowDialog(owner) != DialogResult.OK) return false;
                Choice choice = list.SelectedItem as Choice;
                if (choice == null) return false;
                selectedId = choice.Id;
                selectedName = choice.Description;
                return true;
            }
        }

        private sealed class MovePreview
        {
            public ServiceMove Move;
            public string Service;
            public string Original;
            public string Technician;
            public int Duration;
        }

        private static Label TextLabel(string value, int x, int y, int width)
        {
            return new Label {Text=value, Left=x, Top=y, Width=width, Height=24,
                ForeColor=Color.FromArgb(88,62,40), Font=new Font("Segoe UI",9.4F)};
        }

        private static DataGridView StyledGrid(int x,int y,int width,int height)
        {
            DataGridView grid=new DataGridView { Left=x,Top=y,Width=width,Height=height,
                AllowUserToAddRows=false, AllowUserToDeleteRows=false, AllowUserToResizeRows=false,
                ReadOnly=true, MultiSelect=false, SelectionMode=DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible=false, BorderStyle=BorderStyle.FixedSingle,
                BackgroundColor=Color.FromArgb(252,248,242), GridColor=Color.FromArgb(225,205,179),
                ColumnHeadersHeight=36,RowTemplate=new DataGridViewRow(),AutoGenerateColumns=false };
            grid.RowTemplate.Height=35;
            grid.EnableHeadersVisualStyles=false;
            grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(88,62,40);
            grid.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
            grid.ColumnHeadersDefaultCellStyle.Font=new Font("Segoe UI Semibold",9F);
            grid.DefaultCellStyle.BackColor=Color.FromArgb(252,248,242);
            grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(230,214,184);
            grid.DefaultCellStyle.SelectionForeColor=Color.FromArgb(44,33,22);
            return grid;
        }

        private static void Column(DataGridView grid, string title, int width)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText=title,Width=width,
                SortMode=DataGridViewColumnSortMode.NotSortable});
        }

        /// <summary>
        /// An administrator selects each booked service with +, chooses its own date,
        /// qualified technician and available start time, and adds it to a review list.
        /// Nothing changes in the database until the caller saves the entire list.
        /// </summary>
        public static bool PickReschedule(IWin32Window owner, DataTable existingLines,
            out List<ServiceMove> plannedMoves, out string reasonText)
        {
            plannedMoves=new List<ServiceMove>();
            reasonText=string.Empty;
            if(existingLines==null || existingLines.Rows.Count==0) return false;
            using(Form dialog=new Form { Text="Reschedule Booked Services", ClientSize=new Size(1100,795),
                FormBorderStyle=FormBorderStyle.FixedDialog, StartPosition=FormStartPosition.CenterParent,
                MinimizeBox=false,MaximizeBox=false,BackColor=Color.FromArgb(252,248,242),
                Font=new Font("Segoe UI",9.5F) })
            {
                Panel header=new Panel { Left=0,Top=0,Width=1100,Height=84,
                    BackColor=Color.FromArgb(88,62,40) };
                header.Controls.Add(new Label {Text="Reschedule booked service(s)",Left=24,Top=14,Width=750,
                    Height=31,ForeColor=Color.White,Font=new Font("Segoe UI Semibold",16F)});
                header.Controls.Add(new Label {Text="Choose a service with +, select an available schedule, then review every change before saving.",
                    Left=24,Top=49,Width=1030,Height=25,ForeColor=Color.FromArgb(240,223,200)});
                dialog.Controls.Add(header);

                dialog.Controls.Add(TextLabel("Booked services — choose + to change a service",24,97,690));
                DataGridView original=StyledGrid(24,124,658,226);
                Column(original,"Booked service",222);
                Column(original,"Current date",113);
                Column(original,"Time",130);
                Column(original,"Assigned staff",126);
                original.Columns.Add(new DataGridViewButtonColumn {HeaderText="",Width=46,
                    UseColumnTextForButtonValue=true,Text="+",FlatStyle=FlatStyle.Flat,
                    DefaultCellStyle=new DataGridViewCellStyle {BackColor=Color.FromArgb(156,113,48),
                        ForeColor=Color.White,SelectionBackColor=Color.FromArgb(156,113,48)} });
                dialog.Controls.Add(original);

                List<DataRow> candidates=new List<DataRow>();
                foreach(DataRow r in existingLines.Rows)
                {
                    if(!string.Equals(Db.Get<string>(r["line_status"]),"Pending",StringComparison.OrdinalIgnoreCase)) continue;
                    candidates.Add(r);
                    TimeSpan t=r["old_start"]==DBNull.Value?TimeSpan.Zero:(TimeSpan)r["old_start"];
                    original.Rows.Add(Db.Get<string>(r["service_name"]),
                        Db.Get<DateTime>(r["old_date"]).ToString("MMM dd, yyyy"),
                        DateTime.Today.Add(t).ToString("h:mm tt"), Db.Get<string>(r["technician"]),"+");
                }
                if(candidates.Count==0) return false;

                Panel editor=new Panel {Left=697,Top=96,Width=379,Height=254,
                    BorderStyle=BorderStyle.FixedSingle,BackColor=Color.FromArgb(246,238,226)};
                editor.Controls.Add(TextLabel("NEW SERVICE SCHEDULE",15,12,340));
                Label current=new Label {Text="Select + beside a booked service.",Left=15,Top=40,
                    Width=345,Height=27,Font=new Font("Segoe UI Semibold",9.5F)};
                editor.Controls.Add(current);
                editor.Controls.Add(TextLabel("New date *",15,72,160));
                editor.Controls.Add(TextLabel("Assigned aesthetician / therapist *",195,72,175));
                DateTimePicker day=new DateTimePicker {Left=15,Top=94,Width=172,MinDate=DateTime.Today,
                    Value=DateTime.Today,Format=DateTimePickerFormat.Short};
                ComboBox staff=new ComboBox {Left=195,Top=94,Width=167,
                    DropDownStyle=ComboBoxStyle.DropDownList};
                editor.Controls.Add(day);editor.Controls.Add(staff);
                editor.Controls.Add(TextLabel("Available starting times *",15,135,260));
                ComboBox startTime=new ComboBox {Left=15,Top=158,Width=172,
                    DropDownStyle=ComboBoxStyle.DropDownList};
                Label roomInfo=TextLabel("",195,136,170);
                roomInfo.Height=55;
                editor.Controls.Add(startTime);editor.Controls.Add(roomInfo);
                Button add=Action("+ Add to Overview",168,208);add.Width=194;
                editor.Controls.Add(add);
                dialog.Controls.Add(editor);

                Label overviewTitle=TextLabel("OVERVIEW — selected service changes",24,364,1000);
                overviewTitle.Font=new Font("Segoe UI Semibold",10.5F);
                dialog.Controls.Add(overviewTitle);
                DataGridView overview=StyledGrid(24,395,1051,198);
                Column(overview,"Service",235);
                Column(overview,"Previous schedule",192);
                Column(overview,"New date",135);
                Column(overview,"Available time",116);
                Column(overview,"Assigned staff",234);
                overview.Columns.Add(new DataGridViewButtonColumn {HeaderText="",Width=100,
                    UseColumnTextForButtonValue=true,Text="Remove",FlatStyle=FlatStyle.Flat});
                dialog.Controls.Add(overview);
                dialog.Controls.Add(TextLabel("Reason for administrator approval *",24,608,600));
                TextBox reason=new TextBox {Left=24,Top=634,Width=1051,Height=75,
                    Multiline=true,ScrollBars=ScrollBars.Vertical};
                dialog.Controls.Add(reason);
                Label note=TextLabel("Changes are saved together. Existing payments and unchanged services stay intact.",
                    24,718,760);
                note.ForeColor=Color.FromArgb(112,78,45);
                dialog.Controls.Add(note);
                Button cancel=Action("Cancel",715,745); cancel.BackColor=Color.FromArgb(252,248,242);
                cancel.ForeColor=Color.FromArgb(88,62,40); cancel.Width=165;
                cancel.DialogResult=DialogResult.Cancel;
                Button confirm=Action("Confirm Reschedule",890,745); confirm.Width=185;
                dialog.Controls.Add(cancel);dialog.Controls.Add(confirm);dialog.CancelButton=cancel;

                DataRow chosen=null;
                bool configuring=false;
                List<MovePreview> proposals=new List<MovePreview>();
                Action refreshTimes=delegate
                {
                    startTime.Items.Clear();
                    if(chosen==null || staff.SelectedValue==null || staff.SelectedValue is DataRowView) return;
                    roomInfo.Text="Room retained: " + Db.Get<string>(chosen["room_name"]);
                    try
                    {
                        List<TimeSpan> available=ServiceReschedulingRepository.AvailableTimes(
                            Db.Get<int>(chosen["appointment_service_id"]),day.Value.Date,
                            Convert.ToInt32(staff.SelectedValue));
                        foreach(TimeSpan time in available)
                            startTime.Items.Add(new Slot {Start=time});
                        if(startTime.Items.Count>0) startTime.SelectedIndex=0;
                        else roomInfo.Text="No available times for this date and staff.";
                    }
                    catch(Exception ex) { roomInfo.Text="Availability unavailable";MessageBox.Show(dialog,ex.Message,"Availability",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
                };
                day.ValueChanged+=delegate {if(!configuring) refreshTimes();};
                staff.SelectedIndexChanged+=delegate {if(!configuring) refreshTimes();};

                original.CellContentClick+=delegate(object sender,DataGridViewCellEventArgs e)
                {
                    if(e.RowIndex<0 || e.ColumnIndex!=4 || e.RowIndex>=candidates.Count) return;
                    chosen=candidates[e.RowIndex];
                    current.Text=Db.Get<string>(chosen["service_name"]);
                    int svc=Db.Get<int>(chosen["service_id"]);
                    try
                    {
                        configuring=true;
                        DataTable staffOptions=ServiceReschedulingRepository.QualifiedStaff(svc);
                        staff.DataSource=null;
                        staff.DisplayMember="full_name"; staff.ValueMember="user_id";
                        staff.DataSource=staffOptions;
                        int currentStaff=Db.Get<int>(chosen["technician_id"]);
                        if(staffOptions.Rows.Count>0 && staffOptions.Select("user_id="+currentStaff).Length>0)
                            staff.SelectedValue=currentStaff;
                        day.Value=Db.Get<DateTime>(chosen["old_date"]).Date<DateTime.Today
                            ?DateTime.Today:Db.Get<DateTime>(chosen["old_date"]).Date;
                        roomInfo.Text="Room retained: "+Db.Get<string>(chosen["room_name"]);
                    }
                    catch(Exception ex) {MessageBox.Show(dialog,ex.Message,"Staff availability",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                    finally { configuring=false; }
                    refreshTimes();
                };

                Action refreshOverview=delegate
                {
                    overview.Rows.Clear();
                    foreach(MovePreview proposal in proposals)
                        overview.Rows.Add(proposal.Service,proposal.Original,
                            proposal.Move.Date.ToString("MMM dd, yyyy"),
                            DateTime.Today.Add(proposal.Move.Start).ToString("h:mm tt"),
                            proposal.Technician,"Remove");
                };
                add.Click+=delegate
                {
                    if(chosen==null) {MessageBox.Show("Choose a service using the + button.");return;}
                    Slot slot=startTime.SelectedItem as Slot;
                    if(slot==null || staff.SelectedValue==null || staff.SelectedValue is DataRowView)
                    {MessageBox.Show("Choose a qualified staff member and an available time.");return;}
                    int lineId=Db.Get<int>(chosen["appointment_service_id"]);
                    proposals.RemoveAll(p=>p.Move.LineId==lineId);
                    proposals.Add(new MovePreview {
                        Service=Db.Get<string>(chosen["service_name"]),
                        Original=Db.Get<DateTime>(chosen["old_date"]).ToString("MMM dd, yyyy")+" / "+
                          DateTime.Today.Add((TimeSpan)chosen["old_start"]).ToString("h:mm tt"),
                        Technician=staff.Text,
                        Move=new ServiceMove {LineId=lineId,Date=day.Value.Date,
                            Start=slot.Start,TechnicianId=Convert.ToInt32(staff.SelectedValue)} });
                    refreshOverview();
                };
                overview.CellContentClick+=delegate(object sender,DataGridViewCellEventArgs e)
                {
                    if(e.RowIndex<0 || e.ColumnIndex!=5 || e.RowIndex>=proposals.Count)return;
                    proposals.RemoveAt(e.RowIndex);refreshOverview();
                };
                confirm.Click+=delegate
                {
                    if(proposals.Count==0) {MessageBox.Show("Add at least one service to the overview.");return;}
                    if(string.IsNullOrWhiteSpace(reason.Text)) {MessageBox.Show("Enter an administrator approval reason.");return;}
                    dialog.DialogResult=DialogResult.OK;dialog.Close();
                };
                if(dialog.ShowDialog(owner)!=DialogResult.OK) return false;
                foreach(MovePreview preview in proposals) plannedMoves.Add(preview.Move);
                reasonText=reason.Text.Trim();
                return plannedMoves.Count>0;
            }
        }

        private sealed class Slot
        {
            public TimeSpan Start;
            public override string ToString() {return DateTime.Today.Add(Start).ToString("h:mm tt");}
        }
    }
}
