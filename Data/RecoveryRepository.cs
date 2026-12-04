using System;
using System.Data;
using System.Data.SqlClient;
using System.Security.Cryptography;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Data
{
    /// <summary>One-time, randomly generated account-recovery codes. Never store a plaintext code.</summary>
    internal static class RecoveryRepository
    {
        private const int MaxAttempts = 5;
        private const int LockMinutes = 15;
        private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        private static string NewCode()
        {
            // Eight symbols from a 32-character alphabet: 40 bits of entropy. One-time
            // use and persistent attempt lockouts are essential for this shorter format.
            char[] symbols = new char[8];
            byte[] random = new byte[32];
            int index = 0;
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                while (index < symbols.Length)
                {
                    rng.GetBytes(random);
                    foreach (byte b in random)
                    {
                        // 256 is divisible by 32: no modulo bias.
                        symbols[index++] = Alphabet[b % Alphabet.Length];
                        if (index == symbols.Length) break;
                    }
                }
            }
            return new string(symbols, 0, 4) + "-" + new string(symbols, 4, 4);
        }

        private static string Normalize(string code)
        {
            return (code ?? "").Trim().ToUpperInvariant().Replace(" ", "").Replace("-", "");
        }

        /// <summary>Return a new single-use key only when this account has none.
        /// Existing keys survive subsequent logins. Forced issuance is for password changes.</summary>
        public static string IssueForLogin(int userId, bool alwaysRotate)
        {
            if (userId <= 0) throw new InvalidOperationException("Sign in before generating recovery codes.");
            string code = null;
            Db.InTransaction(delegate(SqlConnection c, SqlTransaction t)
            {
                object count = Db.Scalar(c, t,
                    "SELECT COUNT(*) FROM AccountRecovery WITH (UPDLOCK,HOLDLOCK) WHERE user_id=@id",
                    Db.P("@id", userId));
                if (!alwaysRotate && Convert.ToInt32(count) > 0) return;
                code = NewCode();
                string hash = PasswordHasher.Hash(Normalize(code));
                Db.Execute(c, t, @"IF EXISTS (SELECT 1 FROM AccountRecovery WHERE user_id=@id)
UPDATE AccountRecovery SET code_hash=@hash,failed_attempts=0,locked_until_utc=NULL,issued_at_utc=GETUTCDATE() WHERE user_id=@id
ELSE INSERT AccountRecovery(user_id,code_hash) VALUES(@id,@hash)", Db.P("@id", userId), Db.P("@hash", hash));
            });
            return code;
        }

        /// <summary>Recovery must be performed with username + code + a new strong password.
        /// Attempts are tracked in the database so restarting the app does not reset them.</summary>
        public static bool ResetWithCode(string username, string code, string newPassword)
        {
            if (!Validators.IsValidPassword(newPassword))
                throw new InvalidOperationException("New password must be at least 8 characters, with a letter and number.");
            string normalized = Normalize(code);
            // Existing long keys issued by an earlier version remain valid once.
            // Every newly issued key uses the new short XXXX-XXXX format.
            if (normalized.Length != 8 && normalized.Length != 20) return false;
            bool succeeded = false;
            Db.InTransaction(delegate(SqlConnection c, SqlTransaction t)
            {
                DataTable row = Db.Query(c, t, @"SELECT TOP 1 r.user_id,r.code_hash,r.failed_attempts,r.locked_until_utc
FROM AccountRecovery r WITH (UPDLOCK,HOLDLOCK)
INNER JOIN Users u ON u.user_id=r.user_id
WHERE u.username=@username AND u.status='Active' AND u.can_login=1", Db.P("@username", (username ?? "").Trim()));
                if (row.Rows.Count == 0) return;
                DataRow record = row.Rows[0];
                int id = Convert.ToInt32(record["user_id"]);
                if (record["locked_until_utc"] != DBNull.Value &&
                    Convert.ToDateTime(record["locked_until_utc"]) > DateTime.UtcNow) return;
                bool matched = PasswordHasher.Verify(normalized, Convert.ToString(record["code_hash"]));
                if (!matched)
                {
                    int attempts = Convert.ToInt32(record["failed_attempts"]) + 1;
                    Db.Execute(c, t, @"UPDATE AccountRecovery SET failed_attempts=@attempts,
locked_until_utc=CASE WHEN @attempts >= @maximum THEN DATEADD(minute,@minutes,GETUTCDATE()) ELSE NULL END
WHERE user_id=@id", Db.P("@attempts", attempts >= MaxAttempts ? 0 : attempts),
                        Db.P("@maximum", MaxAttempts), Db.P("@minutes", LockMinutes), Db.P("@id", id));
                    // When a lock is active, failed_attempts resets; lock cannot be bypassed.
                    if (attempts >= MaxAttempts)
                        Db.Execute(c, t, "UPDATE AccountRecovery SET locked_until_utc=DATEADD(minute,@m,GETUTCDATE()) WHERE user_id=@id",
                            Db.P("@m", LockMinutes), Db.P("@id", id));
                    return;
                }
                Db.Execute(c, t, "UPDATE Users SET password_hash=@hash WHERE user_id=@id",
                    Db.P("@hash", PasswordHasher.Hash(newPassword)), Db.P("@id", id));
                // Consumed code is invalidated immediately. Next successful login issues a new one.
                Db.Execute(c, t, "DELETE FROM AccountRecovery WHERE user_id=@id", Db.P("@id", id));
                succeeded = true;
            });
            return succeeded;
        }

        public static void Invalidate(int userId)
        {
            Db.Execute("DELETE FROM AccountRecovery WHERE user_id=@id", Db.P("@id", userId));
        }
    }
}
