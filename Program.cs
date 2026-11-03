using System;
using System.IO;
using System.Windows.Forms;
using LittleEreseSystemV3.Data;
using LittleEreseSystemV3.Forms;
using LittleEreseSystemV3.Helpers;

namespace LittleEreseSystemV3
{
    internal static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            // --smoketest: build every form/control and check the database, then exit.
            // Used after a change to prove nothing in the UI is broken.
            if (args != null && Array.IndexOf(args, "--smoketest") >= 0)
            {
                SmokeTest.Run();
                return;
            }

            // --preview <ClassName> [--role Admin|Staff]: build one screen, save a PNG of it
            // and exit. Used to check a layout without clicking through the app.
            if (args != null && Array.IndexOf(args, "--preview") >= 0)
            {
                PreviewTool.Run(args);
                return;
            }

            // --reset-admin: last-resort Administrator password reset for the developer / IT person
            // (the password is forgotten AND the recovery key is lost). See EMERGENCY_RESET.txt.
            if (args != null && Array.IndexOf(args, "--reset-admin") >= 0)
            {
                RunEmergencyReset();
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Catch every exception that would otherwise close the app with the ugly
            // "unhandled exception" dialog, and show a friendly message instead.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += new System.Threading.ThreadExceptionEventHandler(OnThreadException);
            AppDomain.CurrentDomain.UnhandledException += new UnhandledExceptionEventHandler(OnDomainException);

            // A fresh clone may not have the database yet: create and fill it here, before
            // anything else touches it. An existing database is never dropped or altered.
            try
            {
                DatabaseBootstrapper.EnsureDatabase();
            }
            catch (Exception ex)
            {
                Messages.Error(ex.Message);
                return;
            }

            // Without a reachable database nothing works, so say so and stop instead of
            // letting the login screen fail in a confusing way.
            string databaseError;
            if (!Db.CanConnect(out databaseError))
            {
                Messages.Error(databaseError);
                return;
            }

            // Sample-data build: preserve all current business records, ensure the standard
            // sample staff/technician roster exists, and append the sample dataset once.
            // The sample marker prevents duplicate records on later starts.
            try
            {
                DemoDataSeeder.EnsureDemoUsers();
                DemoDataSeeder.EnsureDemoData();
            }
            catch (Exception ex)
            {
                Messages.DbError(ex);
            }

            Application.Run(new LoginForm());
        }

        /// <summary>Opens only the emergency reset window (no login), after making sure the database is ready.</summary>
        private static void RunEmergencyReset()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                DatabaseBootstrapper.EnsureDatabase();
            }
            catch (Exception ex)
            {
                Messages.Error(ex.Message);
                return;
            }

            Application.Run(new EmergencyResetForm());
        }

        /// <summary>Exceptions raised on the UI thread (button clicks, timers, Load events).</summary>
        private static void OnThreadException(object sender, System.Threading.ThreadExceptionEventArgs e)        {
            Report(e == null ? null : e.Exception);
        }

        /// <summary>
        /// Exceptions raised on other threads. The app cannot be kept alive here, so we only log it.
        /// </summary>
        private static void OnDomainException(object sender, UnhandledExceptionEventArgs e)
        {
            Report(e == null ? null : e.ExceptionObject as Exception);
        }

        /// <summary>Shows the plain-English message and writes the technical details to error.log.</summary>
        private static void Report(Exception exception)
        {
            if (exception == null) return;

            LogError(exception);

            try
            {
                Messages.Error(Db.Describe(exception));
            }
            catch
            {
                // Showing the message must never cause a second failure.
            }
        }

        /// <summary>
        /// Appends the full exception (with a timestamp) to error.log next to the exe.
        /// This runs while the app is already broken, so it swallows every problem of its own.
        /// </summary>
        private static void LogError(Exception exception)
        {
            if (exception == null) return;

            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "error.log");
                string entry =
                    "==============================================================" + Environment.NewLine +
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine +
                    exception.ToString() + Environment.NewLine + Environment.NewLine;

                File.AppendAllText(path, entry);
            }
            catch
            {
                // No log file (read-only folder, disk full): the message box is still shown.
            }
        }
    }
}
