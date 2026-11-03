using System;
using System.Data;

namespace LittleEreseSystemV3.Data
{
    /// <summary>
    /// Every database rule about Services and their categories lives here.
    /// Forms call these methods only - they never write SQL themselves.
    /// Services are never deleted: an unused service is set to 'Archived' instead.
    /// </summary>
    internal static class ServiceRepository
    {
        public const string ScheduleSingle = "Single";
        public const string ScheduleFixed = "Fixed";
        public const string ScheduleFlexible = "Flexible";

        public const string UnitDay = "Day";
        public const string UnitWeek = "Week";
        public const string UnitMonth = "Month";

        public const string PricingPerSession = "Per Session";
        public const string PricingWholePackage = "Whole Package";

        private const string ServiceColumns =
            "s.service_id, s.category_id, c.category_name, s.service_name, s.description, s.price, " +
            "s.duration_minutes, s.default_total_sessions, s.pricing_mode, s.schedule_type, s.interval_value, " +
            "s.interval_unit, s.min_interval_value, s.max_interval_value, s.status";

        /// <summary>All service categories (category_id, category_name), sorted by name.</summary>
        public static DataTable GetCategories()
        {
            return Db.Query(
                "SELECT category_id, category_name FROM ServiceCategories ORDER BY category_name");
        }

        /// <summary>The services shown in the Services grid.</summary>
        public static DataTable GetServices(string search, int categoryId, string status)
        {
            string sql =
                "SELECT " + ServiceColumns + " " +
                "FROM Services s " +
                "INNER JOIN ServiceCategories c ON c.category_id = s.category_id " +
                "WHERE (@search = '' OR s.service_name LIKE @like OR c.category_name LIKE @like) " +
                "  AND (@category_id = 0 OR s.category_id = @category_id) " +
                "  AND (@status = 'All' OR s.status = @status) " +
                "ORDER BY c.category_name, s.service_name";

            string term = search == null ? string.Empty : search.Trim();

            return Db.Query(sql,
                Db.P("@search", term),
                Db.P("@like", "%" + term + "%"),
                Db.P("@category_id", categoryId),
                Db.P("@status", status ?? "All"));
        }

        /// <summary>One service row, or null when the id no longer exists.</summary>
        public static DataRow GetById(int serviceId)
        {
            DataTable table = Db.Query(
                "SELECT " + ServiceColumns + " " +
                "FROM Services s INNER JOIN ServiceCategories c ON c.category_id = s.category_id " +
                "WHERE s.service_id = @service_id",
                Db.P("@service_id", serviceId));

            return table.Rows.Count == 0 ? null : table.Rows[0];
        }

        /// <summary>The Active services used by the booking screen.</summary>
        public static DataTable GetActiveForBooking()
        {
            return Db.Query(
                "SELECT " + ServiceColumns + " " +
                "FROM Services s " +
                "INNER JOIN ServiceCategories c ON c.category_id = s.category_id " +
                "WHERE s.status = 'Active' " +
                "ORDER BY c.category_name, s.service_name");
        }

        public static bool ServiceNameExists(string serviceName, int categoryId, int excludeServiceId)
        {
            if (string.IsNullOrWhiteSpace(serviceName)) return false;

            object count = Db.Scalar(
                "SELECT COUNT(*) FROM Services " +
                "WHERE service_name = @service_name AND category_id = @category_id " +
                "  AND service_id <> @exclude_id",
                Db.P("@service_name", serviceName.Trim()),
                Db.P("@category_id", categoryId),
                Db.P("@exclude_id", excludeServiceId));

            return Convert.ToInt32(count) > 0;
        }

        /// <summary>Inserts a service and returns its new service_id.</summary>
        public static int Add(int categoryId, string serviceName, string description, decimal price,
            int durationMinutes, int defaultTotalSessions, string pricingMode, string scheduleType, int intervalValue,
            string intervalUnit, int minIntervalValue, int maxIntervalValue, string status)
        {
            string name = serviceName == null ? string.Empty : serviceName.Trim();

            if (ServiceNameExists(name, categoryId, 0))
                throw new InvalidOperationException("A service with this name already exists in the selected category.");

            // Every catalog service is the price/duration of ONE visit. The client chooses
            // repeat sessions while booking, so service maintenance must not hard-code a package.
            defaultTotalSessions = 1;
            pricingMode = PricingPerSession;
            scheduleType = ScheduleSingle;
            intervalValue = 0;
            intervalUnit = null;
            minIntervalValue = 0;
            maxIntervalValue = 0;

            object id = Db.Scalar(
                "INSERT INTO Services (category_id, service_name, description, price, duration_minutes, " +
                "default_total_sessions, pricing_mode, schedule_type, interval_value, interval_unit, min_interval_value, max_interval_value, status) " +
                "VALUES (@category_id, @service_name, @description, @price, @duration_minutes, " +
                "@default_total_sessions, @pricing_mode, @schedule_type, @interval_value, @interval_unit, @min_interval_value, @max_interval_value, @status); " +
                "SELECT CAST(SCOPE_IDENTITY() AS int);",
                Db.P("@category_id", categoryId), Db.P("@service_name", name), Db.P("@description", description),
                Db.P("@price", price), Db.P("@duration_minutes", durationMinutes),
                Db.P("@default_total_sessions", defaultTotalSessions), Db.P("@pricing_mode", pricingMode), Db.P("@schedule_type", scheduleType),
                Db.P("@interval_value", intervalValue > 0 ? (object)intervalValue : DBNull.Value),
                Db.P("@interval_unit", string.IsNullOrEmpty(intervalUnit) ? (object)DBNull.Value : intervalUnit),
                Db.P("@min_interval_value", minIntervalValue > 0 ? (object)minIntervalValue : DBNull.Value),
                Db.P("@max_interval_value", maxIntervalValue > 0 ? (object)maxIntervalValue : DBNull.Value),
                Db.P("@status", status));

            return Convert.ToInt32(id);
        }

        /// <summary>Updates a service. The service_id is not changed.</summary>
        public static void Update(int serviceId, int categoryId, string serviceName, string description,
            decimal price, int durationMinutes, int defaultTotalSessions, string pricingMode, string scheduleType, int intervalValue,
            string intervalUnit, int minIntervalValue, int maxIntervalValue, string status)
        {
            string name = serviceName == null ? string.Empty : serviceName.Trim();

            if (ServiceNameExists(name, categoryId, serviceId))
                throw new InvalidOperationException("A service with this name already exists in the selected category.");

            // Every catalog service is the price/duration of ONE visit. The client chooses
            // repeat sessions while booking, so service maintenance must not hard-code a package.
            defaultTotalSessions = 1;
            pricingMode = PricingPerSession;
            scheduleType = ScheduleSingle;
            intervalValue = 0;
            intervalUnit = null;
            minIntervalValue = 0;
            maxIntervalValue = 0;

            Db.Execute(
                "UPDATE Services SET category_id = @category_id, service_name = @service_name, description = @description, " +
                "price = @price, duration_minutes = @duration_minutes, default_total_sessions = @default_total_sessions, " +
                "pricing_mode = @pricing_mode, schedule_type = @schedule_type, interval_value = @interval_value, interval_unit = @interval_unit, " +
                "min_interval_value = @min_interval_value, max_interval_value = @max_interval_value, status = @status " +
                "WHERE service_id = @service_id",
                Db.P("@category_id", categoryId), Db.P("@service_name", name), Db.P("@description", description),
                Db.P("@price", price), Db.P("@duration_minutes", durationMinutes),
                Db.P("@default_total_sessions", defaultTotalSessions), Db.P("@pricing_mode", pricingMode), Db.P("@schedule_type", scheduleType),
                Db.P("@interval_value", intervalValue > 0 ? (object)intervalValue : DBNull.Value),
                Db.P("@interval_unit", string.IsNullOrEmpty(intervalUnit) ? (object)DBNull.Value : intervalUnit),
                Db.P("@min_interval_value", minIntervalValue > 0 ? (object)minIntervalValue : DBNull.Value),
                Db.P("@max_interval_value", maxIntervalValue > 0 ? (object)maxIntervalValue : DBNull.Value),
                Db.P("@status", status), Db.P("@service_id", serviceId));
        }


        private static string NormalizePricingMode(int sessions, string pricingMode)
        {
            if (sessions <= 1) return PricingPerSession;
            if (pricingMode != PricingPerSession && pricingMode != PricingWholePackage)
                throw new InvalidOperationException("Choose whether the service price is Per Session or for the Whole Package.");
            return pricingMode;
        }

        private static void NormalizeSchedule(int sessions, ref string scheduleType, ref int intervalValue,
            ref string intervalUnit, ref int minIntervalValue, ref int maxIntervalValue)
        {
            if (sessions <= 1)
            {
                scheduleType = ScheduleSingle;
                intervalValue = 0;
                intervalUnit = null;
                minIntervalValue = 0;
                maxIntervalValue = 0;
                return;
            }

            if (scheduleType != ScheduleFixed && scheduleType != ScheduleFlexible)
                throw new InvalidOperationException("Multi-session services must use a Fixed or Flexible interval schedule.");
            if (intervalValue < 1)
                throw new InvalidOperationException("Enter a recommended interval greater than zero.");
            if (intervalUnit != UnitDay && intervalUnit != UnitWeek && intervalUnit != UnitMonth)
                throw new InvalidOperationException("Choose Days, Weeks, or Months for the session interval.");

            if (scheduleType == ScheduleFixed)
            {
                minIntervalValue = intervalValue;
                maxIntervalValue = intervalValue;
            }
            else
            {
                if (minIntervalValue < 1 || maxIntervalValue < 1 || minIntervalValue > intervalValue || intervalValue > maxIntervalValue)
                    throw new InvalidOperationException("For a flexible schedule, use Minimum <= Recommended <= Maximum.");
            }
        }

        public static string ScheduleDescription(DataRow row)
        {
            if (row == null) return "-";
            return "One-session base service; repeat sessions are client-selected and scheduled weekly.";
        }


        public static string PricingDescription(DataRow row)
        {
            return row == null ? "-" : PricingPerSession + " (listed price is for one visit)";
        }

        public static void SetStatus(int serviceId, string status)
        {
            Db.Execute("UPDATE Services SET status = @status WHERE service_id = @service_id",
                Db.P("@status", status), Db.P("@service_id", serviceId));
        }
    }
}
