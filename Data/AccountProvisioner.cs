using System;
using System.Data;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3.Data
{
    /// <summary>
    /// On a fresh installation, repair the placeholder administrator password.
    /// The seven paper-aligned staff accounts are provisioned once by Migration_28,
    /// so deactivated accounts are never inadvertently recreated at startup.
    /// </summary>
    internal static class AccountProvisioner
    {
        // Retain the established fresh-install login procedure for existing projects.
        // A default password must be changed immediately by the administrator.
        private const string InitialAdminPassword = "Admin@123";

        public static void EnsureAdminAccount()
        {
            EnsureAdminPassword();
        }

        private static void EnsureAdminPassword()
        {
            DataTable users = Db.Query(
                "SELECT user_id, password_hash FROM Users WHERE username=@name AND role='Admin'",
                Db.P("@name", "admin"));
            if (users.Rows.Count == 0) return;

            DataRow admin = users.Rows[0];
            string stored = Db.Get<string>(admin["password_hash"]);
            if (string.IsNullOrWhiteSpace(stored) ||
                string.Equals(stored.Trim(), "REPLACE_WITH_HASH", StringComparison.OrdinalIgnoreCase))
            {
                UserRepository.SetPassword(Db.Get<int>(admin["user_id"]), InitialAdminPassword);
            }
        }

    }
}
