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

            // Only the two shared login identities may authenticate. Technician rows stay in Users
            // only so existing appointments/commissions keep their foreign keys and historical names.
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
            if (LoginAccountExistsForRole(role, 0))
            {
                throw new InvalidOperationException(
                    "Little Erese uses one shared " + role + " login. Edit the existing account instead of creating another one.");
            }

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
        /// Creates a technician identity that can be assigned to services but can never sign in.
        /// Keeping technician rows in Users preserves the existing appointment/commission foreign keys.
        /// </summary>
        public static int CreateTechnician(string fullName, string internalUsername, string specialty, string contactNumber)
        {
            string hash = PasswordHasher.Hash(Guid.NewGuid().ToString("N"));
            object id = Db.Scalar(
                "INSERT INTO Users (full_name, username, password_hash, role, specialty, contact_number, can_login, is_technician, status) " +
                "VALUES (@full_name, @username, @password_hash, 'Staff', @specialty, @contact_number, 0, 1, 'Active'); " +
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
            Db.Execute(
                "UPDATE Users SET password_hash = @password_hash WHERE user_id = @user_id",
                Db.P("@password_hash", PasswordHasher.Hash(newPassword)),
                Db.P("@user_id", userId));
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

            if (LoginAccountExistsForRole(role, userId))
            {
                throw new InvalidOperationException(
                    "Little Erese uses one shared " + role + " login. Another " + role + " account already exists.");
            }

            Db.Execute(
                "UPDATE Users SET full_name = @full_name, role = @role, specialty = NULL, " +
                "       contact_number = @contact_number, can_login = 1, is_technician = 0, status = @status " +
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
        /// they do not have login access.
        /// </summary>
        public static DataTable GetTechnicians(string search, string status)
        {
            string term = search == null ? string.Empty : search.Trim();
            return Db.Query(
                "SELECT user_id, full_name, specialty, contact_number, status, created_at " +
                "FROM Users WHERE is_technician = 1 " +
                "AND (@search = '' OR full_name LIKE @like OR specialty LIKE @like OR contact_number LIKE @like) " +
                "AND (@status = 'All' OR status = @status) ORDER BY full_name",
                Db.P("@search", term),
                Db.P("@like", "%" + term + "%"),
                Db.P("@status", string.IsNullOrEmpty(status) ? "All" : status));
        }

        public static void UpdateTechnician(int userId, string fullName, string specialty, string contactNumber, string status)
        {
            Db.Execute(
                "UPDATE Users SET full_name = @full_name, specialty = @specialty, contact_number = @contact_number, " +
                "can_login = 0, is_technician = 1, role = 'Staff', status = @status WHERE user_id = @user_id",
                Db.P("@full_name", fullName),
                Db.P("@specialty", specialty),
                Db.P("@contact_number", contactNumber),
                Db.P("@status", status),
                Db.P("@user_id", userId));
        }

        public static void SetTechnicianStatus(int userId, string status)
        {
            Db.Execute(
                "UPDATE Users SET status = @status, can_login = 0, is_technician = 1 WHERE user_id = @user_id",
                Db.P("@status", status),
                Db.P("@user_id", userId));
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
                "AND (specialty = @specialty OR (specialty IS NULL AND LOWER(full_name) LIKE @fallback)) " +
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
        /// One place for the "do not lock yourself out" rules, shared by Update and SetStatus.
        /// WHY: without this the owner could deactivate the only Admin account and nobody
        /// could ever sign in to fix it.
        /// </summary>
        private static void EnsureRoleAndStatusChangeAllowed(
            int userId, string currentRole, string currentStatus, string newRole, string newStatus)
        {
            bool isSelf = userId == Session.UserId;
            bool losesAdminRole = IsAdminRole(currentRole) && !IsAdminRole(newRole);
            bool becomesInactive = IsActiveStatus(currentStatus) && !IsActiveStatus(newStatus);

            if (isSelf && losesAdminRole)
            {
                throw new InvalidOperationException("You cannot change your own role.");
            }

            if (isSelf && becomesInactive)
            {
                throw new InvalidOperationException("You cannot deactivate your own account.");
            }

            // Only the LAST Active Admin is protected - a second Admin may be changed freely.
            if (IsAdminRole(currentRole) && IsActiveStatus(currentStatus) &&
                (losesAdminRole || becomesInactive) && CountActiveAdmins() <= 1)
            {
                throw new InvalidOperationException(
                    "This is the last active Admin. Promote or activate another Admin first.");
            }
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
