Little Erese Sample Data Build

This build uses the original database name: LittleEresesDB.
Existing records are preserved. A one-time sample dataset is appended when this build starts.

Sample data added:
- A shared Staff login only when the database does not already have one
- 4 Sample Aesthetician technician profiles
- 2 Sample Massage Therapist technician profiles
- 1 Sample Nurse technician profile
- 12 clearly labeled sample clients (first names begin with "Sample")
- Completed appointments and fully paid transactions
- Upcoming schedules with 50% downpayments
- Partial/unpaid billing examples and payment history
- PRP / multi-session package progress examples
- Cancelled appointments with forfeited downpayments
- Commission records and activity-log examples

Default credentials on a fresh database:
Admin: admin / Admin@123
Staff: staff / Staff@123

Important:
- If your restored database already has an Admin or Staff login with a custom password, that account/password is preserved.
- Technician profiles are assignment identities and cannot log in.
- Existing clients, appointments, billing, payments and other records are not deleted.
- The sample dataset is inserted only once using the database marker:
  LittleErese_SampleDataSeeded_v20_20261101

CLIENT-SELECTED SESSION WORKFLOW (Migration 20)
------------------------------------------------
- Every service in Services is a one-session catalog item. The displayed price is the price of one visit.
- The number of repeat sessions is selected in New Appointment, not in Service Maintenance.
- If Sessions > 1, follow-up appointments are automatically created every 7 days at the same time, subject to client/staff/nurse/room availability.
- Payment plan: 50% of the complete selected treatment plan is required first; the remaining 50% is divided equally among Sessions 2..N.
  Example: 3 sessions = 50% / 25% / 25%.
- Advance payments are applied to the current installment first, then to the next weekly session balances.
- Initial and later payments record the staff member who received/processed the payment. Billing shows the appointment creator and payment receiver.
