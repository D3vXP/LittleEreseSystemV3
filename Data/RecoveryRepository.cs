using System;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Data
{
    /// <summary>
    /// The Administrator recovery key.
    /// WHY it exists: the program is offline and has one shared Administrator login, so nobody
    /// else can reset that password. The Administrator keeps a one-time recovery key (printed or
    /// saved away from this computer) and uses it on the login screen under "Forgot password?".
    /// Only a salted PBKDF2 hash of the key is stored (the same PasswordHasher as passwords),
    /// so the database never holds the key itself. Using the key replaces it with a new one.
    /// </summary>
    internal static class RecoveryRepository
    {
        /// <summary>Length of a key without the dashes (5 groups of 4).</summary>
        public const int KeyLength = 20;

        private const int GroupSize = 4;

        // 32 characters, so one random byte maps onto it with no bias (256 / 32 = 8).
        // I, O, 0 and 1 are left out because they are easy to confuse when written down.
        private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        public enum ResetOutcome
        {
            Success,
            /// <summary>Username or key is wrong, or the account has no key. One answer on purpose.</summary>
            InvalidDetails
        }

        /// <summary>True when this account already has a recovery key.</summary>
        public static bool HasKey(int userId)
        {
            object count = Db.Scalar(
                "SELECT COUNT(*) FROM Users WHERE user_id = @user_id AND recovery_key_hash IS NOT NULL",
                Db.P("@user_id", userId));

            return Convert.ToInt32(count) > 0;
        }

        /// <summary>When the current key was created, or null when there is none.</summary>
        public static DateTime? KeyCreatedAt(int userId)
        {
            object value = Db.Scalar(
                "SELECT recovery_key_created_at FROM Users WHERE user_id = @user_id AND recovery_key_hash IS NOT NULL",
                Db.P("@user_id", userId));

            if (value == null || value == DBNull.Value) return null;
            return Convert.ToDateTime(value);
        }

        /// <summary>
        /// Creates a NEW recovery key for the signed-in Administrator and returns it as
        /// "XXXX-XXXX-XXXX-XXXX-XXXX". The current password must be right; returns null when it
        /// is not. Any older key stops working. The key is returned once and never stored.
        /// </summary>
        public static string GenerateKey(int userId, string currentPassword)
        {
            if (string.IsNullOrEmpty(currentPassword)) return null;

            DataTable table = Db.Query(
                "SELECT password_hash FROM Users " +
                "WHERE user_id = @user_id AND role = 'Admin' AND can_login = 1 AND status = 'Active'",
                Db.P("@user_id", userId));

            if (table.Rows.Count == 0) return null;

            string storedHash = Db.Get<string>(table.Rows[0]["password_hash"]);
            if (!PasswordHasher.Verify(currentPassword, storedHash)) return null;

            string raw = CreateRawKey();

            Db.Execute(
                "UPDATE Users SET recovery_key_hash = @hash, recovery_key_created_at = GETDATE() " +
                "WHERE user_id = @user_id",
                Db.P("@hash", PasswordHasher.Hash(raw)),
                Db.P("@user_id", userId));

            ActivityRepository.Log(userId, "Recovery Key", "Settings", "Recovery key created");

            return Format(raw);
        }

        /// <summary>
        /// Sets a new password for the Administrator account when the recovery key is right, and
        /// replaces the key with a new one (newKey, formatted). The caller must already have checked
        /// that newPassword follows the password rule. The key can only be used once: the UPDATE only
        /// succeeds while the stored key hash is still the one that was verified.
        /// </summary>
        public static ResetOutcome ResetPassword(string username, string recoveryKey, string newPassword, out string newKey)
        {
            newKey = null;

            string typed = Normalize(recoveryKey);
            if (string.IsNullOrWhiteSpace(username) || typed.Length != KeyLength) return ResetOutcome.InvalidDetails;
            if (string.IsNullOrEmpty(newPassword)) return ResetOutcome.InvalidDetails;

            DataTable table = Db.Query(
                "SELECT user_id, recovery_key_hash FROM Users " +
                "WHERE username = @username AND role = 'Admin' AND can_login = 1 AND status = 'Active'",
                Db.P("@username", username.Trim()));

            if (table.Rows.Count == 0) return ResetOutcome.InvalidDetails;

            int userId = Db.Get<int>(table.Rows[0]["user_id"]);
            string storedKeyHash = Db.Get<string>(table.Rows[0]["recovery_key_hash"]);

            if (string.IsNullOrEmpty(storedKeyHash)) return ResetOutcome.InvalidDetails;
            if (!PasswordHasher.Verify(typed, storedKeyHash)) return ResetOutcome.InvalidDetails;

            string raw = CreateRawKey();

            int changed = Db.Execute(
                "UPDATE Users SET password_hash = @password_hash, " +
                "       recovery_key_hash = @new_key_hash, recovery_key_created_at = GETDATE() " +
                "WHERE user_id = @user_id AND recovery_key_hash = @old_key_hash",
                Db.P("@password_hash", PasswordHasher.Hash(newPassword)),
                Db.P("@new_key_hash", PasswordHasher.Hash(raw)),
                Db.P("@user_id", userId),
                Db.P("@old_key_hash", storedKeyHash));

            if (changed != 1) return ResetOutcome.InvalidDetails;

            newKey = Format(raw);

            ActivityRepository.Log(userId, "Password Reset", "Authentication",
                "Administrator password reset with the recovery key");

            return ResetOutcome.Success;
        }

        /// <summary>
        /// LAST RESORT, used only by the "--reset-admin" start-up option (see EMERGENCY_RESET.txt).
        /// Sets a new password on the active Administrator account and replaces its recovery key.
        /// The Windows user name is written to the Activity Log. Returns false when no active
        /// Administrator exists. The caller must already have checked the password rule.
        /// </summary>
        public static bool EmergencyResetAdmin(string newPassword, out string username, out string newKey)
        {
            username = null;
            newKey = null;

            if (string.IsNullOrEmpty(newPassword)) return false;

            DataTable table = Db.Query(
                "SELECT user_id, username FROM Users " +
                "WHERE role = 'Admin' AND can_login = 1 AND status = 'Active' ORDER BY user_id");

            if (table.Rows.Count == 0) return false;

            int userId = Db.Get<int>(table.Rows[0]["user_id"]);
            string adminName = Db.Get<string>(table.Rows[0]["username"]);
            string raw = CreateRawKey();

            Db.Execute(
                "UPDATE Users SET password_hash = @password_hash, " +
                "       recovery_key_hash = @key_hash, recovery_key_created_at = GETDATE() " +
                "WHERE user_id = @user_id",
                Db.P("@password_hash", PasswordHasher.Hash(newPassword)),
                Db.P("@key_hash", PasswordHasher.Hash(raw)),
                Db.P("@user_id", userId));

            ActivityRepository.Log(userId, "Emergency Reset", "Authentication",
                "Administrator password reset with the emergency command (Windows user: " + Environment.UserName + ")");

            username = adminName;
            newKey = Format(raw);
            return true;
        }

        /// <summary>Upper case, with everything except letters and digits removed (dashes, spaces).</summary>
        public static string Normalize(string typed)
        {
            if (string.IsNullOrEmpty(typed)) return string.Empty;

            StringBuilder text = new StringBuilder();
            foreach (char c in typed.ToUpperInvariant())
            {
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) text.Append(c);
            }
            return text.ToString();
        }

        /// <summary>"ABCDEFGHJKLMNPQRSTUV" becomes "ABCD-EFGH-JKLM-NPQR-STUV".</summary>
        public static string Format(string raw)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < raw.Length; i++)
            {
                if (i > 0 && i % GroupSize == 0) text.Append('-');
                text.Append(raw[i]);
            }
            return text.ToString();
        }

        /// <summary>20 characters from a cryptographically secure random source.</summary>
        private static string CreateRawKey()
        {
            byte[] bytes = new byte[KeyLength];
            using (RandomNumberGenerator random = RandomNumberGenerator.Create())
            {
                random.GetBytes(bytes);
            }

            char[] chars = new char[KeyLength];
            for (int i = 0; i < KeyLength; i++) chars[i] = Alphabet[bytes[i] & 31];
            return new string(chars);
        }
    }
}
