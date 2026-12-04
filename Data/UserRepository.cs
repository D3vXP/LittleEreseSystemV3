using System;
using System.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Data
{
    /// <summary>
    /// Every database rule about Users (login, unique usernames, creating accounts) lives here.
    /// Forms only call these methods - they never write SQL themselves.
    /// </summary>
    internal static class UserRepository
    {
        /// <summary>
        /// Checks a username and password pair.
        /// Returns the user row (user_id, full_name, username, password_hash, role, status) when the
        /// account is Active and the password matches, otherwise null. Never throws for a wrong login.
        /// </summary>
        public static DataRow Authenticate(string username, string password)
        {
            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password)) return null;

            DataTable table = Db.Query(
                "SELECT user_id, full_name, username, password_hash, role, status, can_login, is_technician " +
                "FROM Users WHERE username = @username",
                Db.P("@username", username.Trim()));

            if (table.Rows.Count == 0) return null;

            DataRow row = table.Rows[0];

            // Each signed-in administrator or staff member has a personal login. The can_login
            // flag still protects unprovisioned legacy identities.
            if (!Db.Get<bool>(row["can_login"])) return null;

            // A disabled account must not be able to sign in, even with the right password.
            string status = Db.Get<string>(row["status"]);
            if (!string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase)) return null;

            string storedHash = Db.Get<string>(row["password_hash"]);
            if (!PasswordHasher.Verify(password, storedHash)) return null;

            return row;
        }

        /// <summary>True when a user with this username already exists (usernames are unique in the table).</summary>
        public static bool UsernameExists(string username)
        {
            if (string.IsNullOrEmpty(username)) return false;

            object count = Db.Scalar(
                // UPPER on both sides so "Admin" and "admin" are treated as the same username,
                // whatever collation the database happens to use.
                "SELECT COUNT(*) FROM Users WHERE UPPER(username) = UPPER(@username)",
                Db.P("@username", username.Trim()));

            return Convert.ToInt32(count) > 0;
        }

        /// <summary>
        /// Creates a new account with status 'Active' and returns the new user_id.
        /// The plain password is hashed here so it is never stored in the database.
        /// </summary>
        public static int Create(string fullName, string username, string password, string role, string specialty, string contactNumber)
        {
            string hash = PasswordHasher.Hash(password);

            object id = Db.Scalar(
                "INSERT INTO Users (full_name, username, password_hash, role, specialty, contact_number, can_login, is_technician, status) " +
                "VALUES (@full_name, @username, @password_hash, @role, NULL, @contact_number, 1, 0, 'Active'); " +
                "SELECT CAST(SCOPE_IDENTITY() AS int);",
                Db.P("@full_name", fullName),
                Db.P("@username", username),
                Db.P("@password_hash", hash),
                Db.P("@role", role),
                Db.P("@contact_number", contactNumber));

            return Convert.ToInt32(id);
        }

        /// <summary>
        /// Creates a staff identity, usable for both service assignment and their own login.
        /// Keeping one user id for both roles makes the audit trail unambiguous.
        /// </summary>
        public static int CreateTechnician(string fullName, string internalUsername, string specialty, string contactNumber, string initialPassword)
        {
            if (string.IsNullOrWhiteSpace(initialPassword) || initialPassword.Length < 12)
                throw new InvalidOperationException("A unique staff login requires a temporary password of at least 12 characters.");
            string hash = PasswordHasher.Hash(initialPassword);
            object id = Db.Scalar(
                "INSERT INTO Users (full_name, username, password_hash, role, specialty, contact_number, can_login, is_technician, status) " +
                "VALUES (@full_name, @username, @password_hash, 'Staff', @specialty, @contact_number, 1, 1, 'Active'); " +
                "SELECT CAST(SCOPE_IDENTITY() AS int);",
                Db.P("@full_name", fullName),
                Db.P("@username", internalUsername),
                Db.P("@password_hash", hash),
                Db.P("@specialty", specialty),
                Db.P("@contact_number", contactNumber));
            return Convert.ToInt32(id);
        }

        /// <summary>Replaces the password of an existing account (also used to upgrade an old hash).</summary>
        public static void SetPassword(int userId, string newPassword)
        {
            Db.InTransaction(delegate(System.Data.SqlClient.SqlConnection connection,
                System.Data.SqlClient.SqlTransaction transaction)
            {
                Db.Execute(connection, transaction,
                    "UPDATE Users SET password_hash = @hash WHERE user_id = @id",
                    Db.P("@hash", PasswordHasher.Hash(newPassword)), Db.P("@id", userId));
                Db.Execute(connection, transaction,
                    "DELETE FROM AccountRecovery WHERE user_id = @id", Db.P("@id", userId));
            });
        }


        /// <summary>
        /// Creates a personal Staff login and, for treatment staff, the approved qualifications.
        /// Both changes use one transaction to avoid orphaned or partially configured accounts.
        /// </summary>
        public static int CreateManagedStaff(string name, string username, string password,
            string contact, bool isTechnician, System.Collections.Generic.IEnumerable<string> specialties)
        {
            if (!Session.IsAdmin) throw new InvalidOperationException("Administrator access is required.");
            ValidateManagedStaff(name, username, contact, password, true);
            System.Collections.Generic.List<string> selected = ValidateManagedSpecialties(isTechnician, specialties);
            int result = 0;
            string hash = PasswordHasher.Hash(password);
            Db.InTransaction(delegate(System.Data.SqlClient.SqlConnection connection,
                System.Data.SqlClient.SqlTransaction transaction)
            {
                EnsureAvailableUsername(connection, transaction, username, 0);
                CheckManagedSpecialties(connection, transaction, selected);
                result = Convert.ToInt32(Db.Scalar(connection, transaction,
                    "INSERT INTO Users(full_name,username,password_hash,role,specialty,contact_number,can_login,is_technician,status) " +
                    "VALUES(@name,@username,@hash,'Staff',@specialty,@contact,1,@technician,'Active'); SELECT CAST(SCOPE_IDENTITY() AS INT);",
                    Db.P("@name", name.Trim()), Db.P("@username", username.Trim()),
                    Db.P("@hash", hash), Db.P("@specialty", isTechnician ? (object)selected[0] : DBNull.Value),
                    Db.P("@contact", (object)(contact ?? string.Empty).Trim()), Db.P("@technician", isTechnician)));
                InsertManagedSpecialties(connection, transaction, result, selected);
            });
            ActivityRepository.Log(Session.UserId, "Add Staff", "Staff Management", name.Trim());
            return result;
        }

        /// <summary>Admin-only password reset for an existing individual Staff account.
        /// Does not require unrelated profile fields (legacy sample accounts may have no phone).
        /// Password hash replacement and recovery-key invalidation are atomic.</summary>
        public static void ResetManagedStaffPassword(int userId, string newPassword)
        {
            if (!Session.IsAdmin) throw new InvalidOperationException("Administrator access is required.");
            if (!Validators.IsValidPassword(newPassword))
                throw new InvalidOperationException("Use at least 8 characters including a letter and a number.");
            Db.InTransaction(delegate(System.Data.SqlClient.SqlConnection connection,
                System.Data.SqlClient.SqlTransaction transaction)
            {
                int found = Convert.ToInt32(Db.Scalar(connection, transaction,
                    "SELECT COUNT(*) FROM Users WHERE user_id=@id AND role='Staff'",
                    Db.P("@id", userId)));
                if (found != 1) throw new InvalidOperationException("Staff account was not found.");
                int updated = Db.Execute(connection, transaction,
                    "UPDATE Users SET password_hash=@hash WHERE user_id=@id AND role='Staff'",
                    Db.P("@hash", PasswordHasher.Hash(newPassword)), Db.P("@id", userId));
                if (updated != 1)
                    throw new InvalidOperationException("Password update did not affect exactly one staff account.");
                object stored = Db.Scalar(connection, transaction,
                    "SELECT password_hash FROM Users WHERE user_id=@id AND role='Staff'",
                    Db.P("@id", userId));
                if (!PasswordHasher.Verify(newPassword, Convert.ToString(stored)))
                    throw new InvalidOperationException("Could not verify the password change. Nothing was saved.");
                Db.Execute(connection, transaction,
                    "DELETE FROM AccountRecovery WHERE user_id=@id", Db.P("@id", userId));
            });
        }

        /// <summary>Updates a personal staff account. An empty password preserves its existing hash.</summary>
        public static void UpdateManagedStaff(int userId, string name, string username,
            string newPassword, string contact, bool isTechnician,
            System.Collections.Generic.IEnumerable<string> specialties)
        {
            if (!Session.IsAdmin) throw new InvalidOperationException("Administrator access is required.");
            ValidateManagedStaff(name, username, contact, newPassword, false);
            System.Collections.Generic.List<string> selected = ValidateManagedSpecialties(isTechnician, specialties);
            Db.InTransaction(delegate(System.Data.SqlClient.SqlConnection connection,
                System.Data.SqlClient.SqlTransaction transaction)
            {
                int exists = Convert.ToInt32(Db.Scalar(connection, transaction,
                    "SELECT COUNT(*) FROM Users WHERE user_id=@id AND role='Staff'",
                    Db.P("@id", userId)));
                if (exists != 1) throw new InvalidOperationException("The selected personal Staff account was not found.");
                EnsureAvailableUsername(connection, transaction, username, userId);
                CheckManagedSpecialties(connection, transaction, selected);
                Db.Execute(connection, transaction,
                    "UPDATE Users SET full_name=@name,username=@username,contact_number=@contact," +
                    "is_technician=@technician,specialty=@specialty,can_login=1 WHERE user_id=@id AND role='Staff'",
                    Db.P("@name", name.Trim()), Db.P("@username", username.Trim()),
                    Db.P("@contact", (object)(contact ?? string.Empty).Trim()),
                    Db.P("@technician", isTechnician),
                    Db.P("@specialty", isTechnician ? (object)selected[0] : DBNull.Value), Db.P("@id", userId));
                Db.Execute(connection, transaction, "DELETE FROM StaffSpecialties WHERE user_id=@id", Db.P("@id", userId));
                InsertManagedSpecialties(connection, transaction, userId, selected);
                if (!string.IsNullOrEmpty(newPassword))
                {
                    int updated = Db.Execute(connection, transaction,
                        "UPDATE Users SET password_hash=@hash WHERE user_id=@id AND role='Staff'",
                        Db.P("@hash", PasswordHasher.Hash(newPassword)), Db.P("@id", userId));
                    if (updated != 1)
                        throw new InvalidOperationException("Password update did not affect exactly one staff account.");
                    object stored = Db.Scalar(connection, transaction,
                        "SELECT password_hash FROM Users WHERE user_id=@id AND role='Staff'",
                        Db.P("@id", userId));
                    if (!PasswordHasher.Verify(newPassword, Convert.ToString(stored)))
                        throw new InvalidOperationException("Could not verify the password change. Nothing was saved.");
                    Db.Execute(connection, transaction, "DELETE FROM AccountRecovery WHERE user_id=@id", Db.P("@id", userId));
                }
            });
            ActivityRepository.Log(Session.UserId, "Edit Staff", "Staff Management", name.Trim());
        }

        private static void ValidateManagedStaff(string name, string username, string contact,
            string password, bool requiredPassword)
        {
            if (!Validators.IsValidName(name))
                throw new InvalidOperationException("Enter a valid staff name.");
            if (!Validators.IsValidUsername(username))
                throw new InvalidOperationException("Username must contain 3–20 letters, numbers, or underscores.");
            string mobile = (contact ?? string.Empty).Trim();
            if (mobile.Length != 11 || !mobile.StartsWith("09", StringComparison.Ordinal)
                || !System.Linq.Enumerable.All(mobile, char.IsDigit))
                throw new InvalidOperationException("Staff contact must be exactly 11 digits beginning with 09.");
            if ((requiredPassword || !string.IsNullOrEmpty(password)) && !Validators.IsValidPassword(password))
                throw new InvalidOperationException("Password must have at least 8 characters, including a letter and a number.");
        }

        private static System.Collections.Generic.List<string> ValidateManagedSpecialties(bool technician,
            System.Collections.Generic.IEnumerable<string> specialties)
        {
            System.Collections.Generic.List<string> result = new System.Collections.Generic.List<string>();
            if (technician)
            {
                foreach (string raw in specialties ?? new string[0])
                {
                    string specialty = (raw ?? string.Empty).Trim();
                    if (specialty.Length > 0 && !result.Exists(item => string.Equals(item, specialty, StringComparison.OrdinalIgnoreCase)))
                        result.Add(specialty);
                }
                if (result.Count == 0)
                    throw new InvalidOperationException("Select at least one qualification for a service-provider account.");
            }
            return result;
        }

        private static void EnsureAvailableUsername(System.Data.SqlClient.SqlConnection c,
            System.Data.SqlClient.SqlTransaction t, string username, int ownId)
        {
            int taken = Convert.ToInt32(Db.Scalar(c, t,
                "SELECT COUNT(*) FROM Users WITH (UPDLOCK,HOLDLOCK) WHERE UPPER(username)=UPPER(@name) AND user_id<>@id",
                Db.P("@name", username.Trim()), Db.P("@id", ownId)));
            if (taken > 0) throw new InvalidOperationException("This username is already used by another account.");
        }

        private static void CheckManagedSpecialties(System.Data.SqlClient.SqlConnection c,
            System.Data.SqlClient.SqlTransaction t, System.Collections.Generic.List<string> selected)
        {
            foreach (string specialty in selected)
            {
                int valid = Convert.ToInt32(Db.Scalar(c, t,
                    "SELECT COUNT(*) FROM StaffSpecializationCatalog WHERE specialty=@name AND is_active=1",
                    Db.P("@name", specialty)));
                if (valid != 1) throw new InvalidOperationException("Unknown or inactive specialization: " + specialty);
            }
        }

        private static void InsertManagedSpecialties(System.Data.SqlClient.SqlConnection c,
            System.Data.SqlClient.SqlTransaction t, int userId, System.Collections.Generic.List<string> selected)
        {
            foreach (string specialty in selected)
                Db.Execute(c, t, "INSERT INTO StaffSpecialties(user_id,specialty) VALUES(@id,@specialty)",
                    Db.P("@id", userId), Db.P("@specialty", specialty));
        }

        // ---------------------------------------------------------------------
        // Staff Accounts (the Admin-only screen)
        // ---------------------------------------------------------------------

        /// <summary>
        /// The accounts for the Staff Accounts grid.
        ///   search - matches the full name OR the username (empty = everything)
        ///   status - "All" means every status
        /// Returns user_id, full_name, username, role, contact_number, status, created_at.
        /// </summary>
        public static DataTable GetUsers(string search, string status)
        {
            string sql =
                "SELECT user_id, full_name, username, role, contact_number, status, created_at " +
                "FROM Users " +
                "WHERE can_login = 1 " +
                "  AND (@search = '' OR full_name LIKE @like OR username LIKE @like) " +
                "  AND (@status = 'All' OR status = @status) " +
                "ORDER BY full_name";

            string term = search == null ? string.Empty : search.Trim();

            return Db.Query(sql,
                Db.P("@search", term),
                Db.P("@like", "%" + term + "%"),
                Db.P("@status", status ?? "All"));
        }

        /// <summary>One account row, or null when the id no longer exists.</summary>
        public static DataRow GetById(int userId)
        {
            DataTable table = Db.Query(
                "SELECT user_id, full_name, username, role, specialty, contact_number, can_login, is_technician, status, created_at " +
                "FROM Users WHERE user_id = @user_id",
                Db.P("@user_id", userId));

            return table.Rows.Count == 0 ? null : table.Rows[0];
        }

        /// <summary>
        /// Updates the editable parts of an account (the username never changes).
        /// Throws InvalidOperationException with a clear message when the change would
        /// lock the shop out: nobody may demote or deactivate themselves, and the last
        /// Active Admin may not be demoted or deactivated either.
        /// </summary>
        public static void Update(int userId, string fullName, string role, string specialty, string contact, string status)
        {
            DataRow current = GetById(userId);
            if (current == null)
            {
                throw new InvalidOperationException("This account no longer exists.");
            }

            EnsureRoleAndStatusChangeAllowed(
                userId,
                Db.Get<string>(current["role"]),
                Db.Get<string>(current["status"]),
                role,
                status);

            Db.Execute(
                "UPDATE Users SET full_name = @full_name, role = @role, " +
                "       contact_number = @contact_number, status = @status " +
                "WHERE user_id = @user_id",
                Db.P("@full_name", fullName),
                Db.P("@role", role),
                Db.P("@contact_number", contact),
                Db.P("@status", status),
                Db.P("@user_id", userId));
        }

        /// <summary>
        /// Activates ('Active') or deactivates ('Inactive') an account.
        /// The same lock-out rules as Update apply.
        /// </summary>
        public static void SetStatus(int userId, string status)
        {
            DataRow current = GetById(userId);
            if (current == null)
            {
                throw new InvalidOperationException("This account no longer exists.");
            }

            EnsureRoleAndStatusChangeAllowed(
                userId,
                Db.Get<string>(current["role"]),
                Db.Get<string>(current["status"]),
                Db.Get<string>(current["role"]),
                status);

            Db.Execute(
                "UPDATE Users SET status = @status WHERE user_id = @user_id",
                Db.P("@status", status),
                Db.P("@user_id", userId));
        }

        /// <summary>How many accounts are Admin AND Active. Used to protect the last one.</summary>
        public static int CountActiveAdmins()
        {
            object count = Db.Scalar(
                "SELECT COUNT(*) FROM Users WHERE role = 'Admin' AND can_login = 1 AND status = 'Active'");

            return Convert.ToInt32(count);
        }

        /// <summary>
        /// The signed-in user changes their own password. The current password must be right.
        /// Returns false when it is wrong (the caller shows "Current password is incorrect.").
        /// </summary>
        public static bool ChangeOwnPassword(int userId, string currentPassword, string newPassword)
        {
            DataTable table = Db.Query(
                "SELECT password_hash FROM Users WHERE user_id = @user_id",
                Db.P("@user_id", userId));

            if (table.Rows.Count == 0) return false;

            string storedHash = Db.Get<string>(table.Rows[0]["password_hash"]);
            if (!PasswordHasher.Verify(currentPassword, storedHash)) return false;

            SetPassword(userId, newPassword);
            return true;
        }

        /// <summary>
        /// The technicians a booking may be assigned to: role Staff and status Active.
        /// Returns user_id, full_name - used by the technician drop-downs later.
        /// </summary>
        /// <summary>
        /// Admin technician/staff management grid. These rows are assignment identities only;
        /// staff logins are provisioned by the administrator.
        /// </summary>
        public static DataTable GetTechnicians(string search, string status)
        {
            string term = search == null ? string.Empty : search.Trim();
            return Db.Query(
                "SELECT user_id, full_name, username, specialty, contact_number, can_login, status, created_at " +
                "FROM Users WHERE is_technician = 1 " +
                "AND (@search = '' OR full_name LIKE @like OR specialty LIKE @like OR contact_number LIKE @like) " +
                "AND (@status = 'All' OR status = @status) ORDER BY full_name",
                Db.P("@search", term),
                Db.P("@like", "%" + term + "%"),
                Db.P("@status", string.IsNullOrEmpty(status) ? "All" : status));
        }

        /// <summary>All personal staff logins, including Front Desk (who is not a technician).
        /// This is the administrative roster; appointment assignment uses GetActiveStaff instead.</summary>
        public static DataTable GetStaffManagementUsers(string search, string status)
        {
            string term = (search ?? string.Empty).Trim();
            return Db.Query(
                "SELECT user_id, full_name, username, ISNULL(specialty,'Front Desk') AS specialty, " +
                "contact_number, can_login, status, created_at FROM Users " +
                "WHERE role = 'Staff' AND can_login = 1 " +
                "AND (@search = '' OR full_name LIKE @like OR username LIKE @like OR specialty LIKE @like) " +
                "AND (@status = 'All' OR status = @status) ORDER BY full_name",
                Db.P("@search", term), Db.P("@like", "%" + term + "%"),
                Db.P("@status", string.IsNullOrEmpty(status) ? "All" : status));
        }

        public static void SetStaffAccountStatus(int userId, string status)
        {
            if (!Session.IsAdmin) throw new InvalidOperationException("Admin permission required.");
            Db.Execute("UPDATE Users SET status=@status WHERE user_id=@id AND role='Staff'",
                Db.P("@status", status), Db.P("@id", userId));
        }

        public static DataTable GetStaffSpecialties(int userId)
        {
            return Db.Query("SELECT specialty FROM StaffSpecialties WHERE user_id=@id ORDER BY specialty",
                Db.P("@id", userId));
        }

        public static DataTable GetSpecializationCatalog()
        {
            return Db.Query("SELECT specialty, is_active FROM StaffSpecializationCatalog ORDER BY specialty");
        }

        public static void AddSpecialization(string proposed)
        {
            if (!Session.IsAdmin) throw new InvalidOperationException("Admin permission required.");
            string specialty = (proposed ?? string.Empty).Trim();
            if (specialty.Length < 3 || specialty.Length > 30)
                throw new InvalidOperationException("Enter a specialization of 3 to 30 characters.");
            if (specialty.IndexOf(',') >= 0 || specialty.IndexOf(';') >= 0)
                throw new InvalidOperationException("Specialization names cannot contain commas or semicolons.");
            if (Convert.ToInt32(Db.Scalar(
                "SELECT COUNT(*) FROM StaffSpecializationCatalog WHERE specialty=@name",
                Db.P("@name", specialty))) > 0)
                throw new InvalidOperationException("That specialization is already registered.");
            Db.Execute("INSERT StaffSpecializationCatalog(specialty,is_active) VALUES(@name,1)",
                Db.P("@name", specialty));
            ActivityRepository.Log(Session.UserId, "Add Specialization", "File Maintenance", specialty);
        }

        /// <summary>Retain specialization history while excluding inactive entries from new assignments.</summary>
        public static void SetSpecializationActive(string specialty, bool active)
        {
            if (!Session.IsAdmin) throw new InvalidOperationException("Admin permission required.");
            if (string.IsNullOrWhiteSpace(specialty))
                throw new InvalidOperationException("Select a specialization first.");
            Db.InTransaction(delegate(System.Data.SqlClient.SqlConnection c,
                System.Data.SqlClient.SqlTransaction t)
            {
                object current = Db.Scalar(c, t,
                    "SELECT is_active FROM StaffSpecializationCatalog WITH(UPDLOCK,HOLDLOCK) WHERE specialty=@name",
                    Db.P("@name", specialty));
                if (current == null || current == DBNull.Value)
                    throw new InvalidOperationException("Specialization not found.");
                if (!active)
                {
                    int required = Convert.ToInt32(Db.Scalar(c, t,
                        "SELECT COUNT(*) FROM ServiceCategories WHERE required_specialty=@name",
                        Db.P("@name", specialty)));
                    if (required > 0)
                        throw new InvalidOperationException("This specialization is required by " + required +
                            " service category/categories. Change their required specialization before deactivating it.");
                }
                Db.Execute(c, t,
                    "UPDATE StaffSpecializationCatalog SET is_active=@active WHERE specialty=@name",
                    Db.P("@active", active), Db.P("@name", specialty));
            });
            ActivityRepository.Log(Session.UserId,
                active ? "Reactivate Specialization" : "Deactivate Specialization",
                "File Maintenance", specialty);
        }

        public static string RequiredSpecialtyForCategory(string categoryName)
        {
            string fallback = (categoryName ?? string.Empty).StartsWith("Massage", StringComparison.OrdinalIgnoreCase)
                ? "Massage Therapist" : "Aesthetician";
            object value = Db.Scalar("SELECT required_specialty FROM ServiceCategories WHERE category_name=@category",
                Db.P("@category", categoryName ?? string.Empty));
            if (value == null || value == DBNull.Value || string.IsNullOrWhiteSpace(Convert.ToString(value)))
                return fallback;
            return Convert.ToString(value);
        }

        // Old boolean overload retained for existing callers. The new catalog overload
        // accepts any administrator-defined specialization.
        public static void SetStaffSpecialties(int userId, bool aesthetic, bool massage, bool nurse)
        {
            System.Collections.Generic.List<string> selected = new System.Collections.Generic.List<string>();
            if (aesthetic) selected.Add("Aesthetician");
            if (massage) selected.Add("Massage Therapist");
            if (nurse) selected.Add("Nurse");
            SetStaffSpecialties(userId, selected);
        }

        public static void SetStaffSpecialties(int userId, System.Collections.Generic.IEnumerable<string> names)
        {
            if (!Session.IsAdmin) throw new InvalidOperationException("Admin permission required.");
            System.Collections.Generic.List<string> selected = new System.Collections.Generic.List<string>();
            foreach (string raw in names ?? new string[0])
            {
                string name = (raw ?? string.Empty).Trim();
                if (name.Length == 0) continue;
                if (!selected.Exists(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase)))
                    selected.Add(name);
            }
            if (selected.Count == 0) throw new InvalidOperationException("Select at least one specialization.");
            Db.InTransaction(delegate(System.Data.SqlClient.SqlConnection c, System.Data.SqlClient.SqlTransaction t)
            {
                int eligible = Convert.ToInt32(Db.Scalar(c, t,
                    "SELECT COUNT(*) FROM Users WHERE user_id=@id AND is_technician=1", Db.P("@id", userId)));
                if (eligible == 0) throw new InvalidOperationException("Choose a staff member first.");
                foreach (string specialty in selected)
                {
                    int exists = Convert.ToInt32(Db.Scalar(c, t,
                        "SELECT COUNT(*) FROM StaffSpecializationCatalog WHERE specialty=@name AND is_active=1",
                        Db.P("@name", specialty)));
                    if (exists == 0) throw new InvalidOperationException("Unknown or disabled specialization: " + specialty);
                }
                Db.Execute(c, t, "DELETE FROM StaffSpecialties WHERE user_id=@id", Db.P("@id", userId));
                foreach (string specialty in selected)
                    Db.Execute(c, t, "INSERT StaffSpecialties(user_id,specialty) VALUES(@id,@name)",
                        Db.P("@id", userId), Db.P("@name", specialty));
                Db.Execute(c, t, "UPDATE Users SET specialty=@primary WHERE user_id=@id",
                    Db.P("@primary", selected[0]), Db.P("@id", userId));
            });
            ActivityRepository.Log(Session.UserId, "Edit Specializations", "Staff", "Staff #" + userId);
        }

        public static void UpdateTechnician(int userId, string fullName, string specialty, string contactNumber, string status)
        {
            Db.Execute(
                "UPDATE Users SET full_name = @full_name, specialty = @specialty, contact_number = @contact_number, " +
                "is_technician = 1, role = 'Staff', status = @status WHERE user_id = @user_id",
                Db.P("@full_name", fullName),
                Db.P("@specialty", specialty),
                Db.P("@contact_number", contactNumber),
                Db.P("@status", status),
                Db.P("@user_id", userId));
        }

        public static void SetTechnicianStatus(int userId, string status)
        {
            Db.Execute(
                "UPDATE Users SET status = @status, is_technician = 1 WHERE user_id = @user_id",
                Db.P("@status", status),
                Db.P("@user_id", userId));
        }

        /// <summary>Activate login on an imported legacy staff identity after the admin sets a unique password.</summary>
        public static void EnableTechnicianLogin(int userId, string initialPassword)
        {
            if (!Session.IsAdmin) throw new InvalidOperationException("Only an administrator can enable staff logins.");
            if (string.IsNullOrWhiteSpace(initialPassword) || initialPassword.Length < 12)
                throw new InvalidOperationException("The temporary password must have at least 12 characters.");
            Db.Execute("UPDATE Users SET can_login = 1, password_hash = @hash WHERE user_id = @id AND is_technician = 1",
                Db.P("@hash", PasswordHasher.Hash(initialPassword)), Db.P("@id", userId));
        }

        public static string BuildTechnicianUsername(string fullName)
        {
            string source = string.IsNullOrWhiteSpace(fullName) ? "technician" : fullName.ToLowerInvariant();
            System.Text.StringBuilder clean = new System.Text.StringBuilder();
            foreach (char ch in source)
            {
                if (char.IsLetterOrDigit(ch)) clean.Append(ch);
            }
            string stem = clean.Length == 0 ? "technician" : clean.ToString();
            if (stem.Length > 12) stem = stem.Substring(0, 12);

            string candidate = "tech_" + stem;
            int suffix = 1;
            while (UsernameExists(candidate))
            {
                candidate = "tech_" + stem + suffix.ToString();
                suffix++;
            }
            return candidate;
        }

        /// <summary>Active people who may be identified as the staff member handling a payment.</summary>
        public static DataTable GetActivePaymentHandlers()
        {
            return Db.Query(
                "SELECT user_id, full_name, role, specialty, " +
                "CASE WHEN is_technician = 1 AND specialty IS NOT NULL THEN full_name + ' - ' + specialty " +
                "     WHEN can_login = 1 THEN full_name + ' - ' + role " +
                "     ELSE full_name END AS display_name " +
                "FROM Users WHERE status = 'Active' ORDER BY full_name");
        }

        public static bool IsActivePaymentHandler(int userId)
        {
            if (userId <= 0) return false;
            object count = Db.Scalar("SELECT COUNT(*) FROM Users WHERE user_id = @user_id AND status = 'Active'",
                Db.P("@user_id", userId));
            return Convert.ToInt32(count) > 0;
        }

        public static DataTable GetActiveStaff()
        {
            return Db.Query(
                "SELECT user_id, full_name, specialty FROM Users " +
                "WHERE is_technician = 1 AND status = 'Active' " +
                "ORDER BY full_name");
        }

        public static DataTable GetActiveStaffForService(bool massage)
        {
            return GetActiveStaffBySpecialty(massage ? "Massage Therapist" : "Aesthetician");
        }

        /// <summary>Active technicians limited to the exact specialty required by a service.</summary>
        public static DataTable GetActiveStaffBySpecialty(string specialty)
        {
            string wanted = string.IsNullOrWhiteSpace(specialty) ? "Aesthetician" : specialty.Trim();
            string fallback = "%" + wanted.ToLowerInvariant() + "%";
            return Db.Query(
                "SELECT user_id, full_name, specialty FROM Users " +
                "WHERE is_technician = 1 AND status = 'Active' " +
                "AND ((',' + LOWER(REPLACE(ISNULL(specialty, ''), ' ', '')) + ',') " +
                "LIKE '%,' + LOWER(REPLACE(@specialty, ' ', '')) + ',%' " +
                "OR EXISTS(SELECT 1 FROM StaffSpecialties sp WHERE sp.user_id=Users.user_id AND sp.specialty=@specialty) " +
                "OR (specialty IS NULL AND LOWER(full_name) LIKE @fallback)) " +
                "ORDER BY full_name",
                Db.P("@specialty", wanted), Db.P("@fallback", fallback));
        }

        private static bool LoginAccountExistsForRole(string role, int excludeUserId)
        {
            object count = Db.Scalar(
                "SELECT COUNT(*) FROM Users WHERE can_login = 1 AND role = @role AND user_id <> @exclude_user_id",
                Db.P("@role", role),
                Db.P("@exclude_user_id", excludeUserId));
            return Convert.ToInt32(count) > 0;
        }

        /// <summary>
        /// Administrator accounts are permanent identities for billing and audit history.
        /// No administrator may be deactivated, demoted, or disabled by the application,
        /// even if more than one administrator account exists.
        /// </summary>
        private static void EnsureRoleAndStatusChangeAllowed(
            int userId, string currentRole, string currentStatus, string newRole, string newStatus)
        {
            if (IsAdminRole(currentRole) &&
                (!IsAdminRole(newRole) || !IsActiveStatus(newStatus)))
                throw new InvalidOperationException(
                    "Administrator accounts cannot be deactivated or changed to Staff.");

            if (userId == Session.UserId && IsActiveStatus(currentStatus) && !IsActiveStatus(newStatus))
                throw new InvalidOperationException("You cannot deactivate your own account.");
        }

        private static bool IsAdminRole(string role)
        {
            return string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsActiveStatus(string status)
        {
            return string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase);
        }
    }
}
