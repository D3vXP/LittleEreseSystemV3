# Little Erese's Aesthetics and Spa Management System

A Windows desktop application that runs the day-to-day operations of **Little Erese's Aesthetics and Spa**: booking clients into treatments, assigning therapists and rooms, billing and payments, staff commissions, and business reports.

> Capstone Final Project

---

## Team

| Role | Name |
| --- | --- |
| Project Manager | _Rhaenadine Lacson_ |
| Lead Programmer | _Jhon Rey Cunanan_ |
| Assistant Programmer | _Sean Presinede_ |
| Documentation | _Kier Olidar_ |
| Capstone Adviser | _Aaron bautista_ |

_[STI College Tarlac / BSIT / 4B]_ · _[2026-2027]_

---

## Features

### Front desk (Staff and Admin)

- **Dashboard** – live clock and an at-a-glance view of today's appointments, activity and sales.
- **Scheduling** – book single services or multi-session packages, with a month calendar view. The system matches each service to a qualified therapist and a compatible treatment room, checks for conflicts, and supports rescheduling, cancellations and no-show handling.
- **Billing** – build a bill from an appointment, apply promotions and discounts, accept full or partial payments, track remaining balances, and print receipts.
- **Clients** – register and edit client records, view history, search, and archive clients who are no longer active.
- **Services** – browse the treatment catalog (facials, massage, body treatments, hair removal and more) with prices, duration and pricing mode.
- **Promotions** – view active promos and the services they apply to.

### Owner / Administrator only

- **Staff Management** – add, edit and deactivate staff accounts and their specializations.
- **Commissions** – compute and review therapist commissions, including fully paid package commissions.
- **Reports** – sales by service category, payments by method, promo savings and more, filtered by period, with **Export to CSV** and **Print**.
- **File Maintenance** – manage master data: service categories, treatment rooms, room–service compatibility, and staff specializations.
- **Backup / Restore** – back up the SQL Server database to a `.bak` file, verify it, and restore it.
- **Activity Log** – an audit trail of who did what and when.
- **Settings** – account and system settings.

### Security

- Role-based access: **Admin** (owner) and **Staff** (front desk). Admin-only pages are hidden from staff and blocked even if reached directly.
- Passwords are stored as salted **PBKDF2** hashes (100,000 iterations), never in plain text.
- Single-use **account recovery keys** for forgotten passwords.
- All database queries use parameters (no string-built SQL).

---

## Tech Stack

| Part | Technology |
| --- | --- |
| Language | C# |
| UI | Windows Forms |
| Framework | .NET Framework 4.8 |
| Database | Microsoft SQL Server (LocalDB by default) |
| Data access | ADO.NET (`System.Data.SqlClient`) |
| IDE | Visual Studio 2022 |

No NuGet packages are required.

---

## Getting Started

### Requirements

- Windows 10 or 11
- **Visual Studio 2022** with the **.NET desktop development** workload
- **.NET Framework 4.8** Developer Pack
- **SQL Server Express LocalDB** (installed with the Visual Studio *Data storage and processing* workload, or separately with SQL Server Express)

### 1. Get the code

```bash
git clone https://github.com/D3vXP/LittleEreseSystemV3.git
```

### 2. Open and run

1. Open `LittleEreseSystemV3.slnx` in Visual Studio.
2. Press **F5** (or **Start**).

### 3. Database (automatic)

You don't need to run any SQL by hand. On first launch the app:

1. Connects to the server in `App.config`.
2. Creates the `LittleEresesDB` database if it doesn't exist.
3. Runs `Database/LittleEreses_Database.sql` (schema) and `Database/SeedData.sql` (starting data).
4. Applies every `Database/Migration_*.sql` script in order. Migrations are safe to re-run and never drop an existing database.

### Connection string

Defined in `App.config`:

```xml
<add name="LittleEreseDb"
     connectionString="Server=(localdb)\MSSQLLocalDB;Database=LittleEresesDB;Integrated Security=True;Connect Timeout=10"
     providerName="System.Data.SqlClient" />
```

To use a full SQL Server instance instead of LocalDB, change `Server=` (for example `Server=.\SQLEXPRESS`).

### Default login

| Username | Password |
| --- | --- |
| `admin` | `Admin@123` |

**Change the admin password right after the first login.** Staff accounts are created by the administrator in Staff Management.

---

## Project Structure

```
LittleEreseSystemV3/
├── Program.cs            Entry point: database setup, error handling, opens the login screen
├── App.config            Connection string and runtime settings
├── Forms/                Windows: Login, Main shell, Appointment, Client, Service,
│                         Promotion, Package, Technician, Recovery, Service Operations
├── Controls/             Pages shown inside the main window (uc*): Dashboard, Appointments
│                         (Scheduling), Calendar, Billing, Clients, Services, Promotions,
│                         Commissions, Reports, Staff Management, File Maintenance /
│                         Master Data, Activity Log, Settings
├── Data/                 Repositories: all SQL lives here (Db.cs is the only place that
│                         opens connections; DatabaseBootstrapper.cs creates the database)
├── Database/             Schema, seed data and numbered migration scripts
├── Helpers/              Theme, validation, password hashing, session, CSV export,
│                         grid/receipt printing, icons, messages
├── Assets/Images/        Icons, logos and login artwork
└── Properties/           Assembly info, resources, settings
```

### Main database tables

`Users`, `Clients`, `ClientPackages`, `ServiceCategories`, `Services`, `Promotions`, `PromotionServices`, `Rooms`, `RoomServiceCategories`, `Appointments`, `AppointmentServices`, `AppointmentStaff`, `AppointmentRooms`, `AppointmentHistory`, `Billing`, `Payments`, `Commissions`, `ActivityLog`.

---

## Developer Tools

The executable accepts two command-line switches for testing:

| Command | What it does |
| --- | --- |
| `LittleEreseSystemV3.exe --smoketest` | Builds every form and page and checks the database, then exits. |
| `LittleEreseSystemV3.exe --preview <ClassName> [--role Admin\|Staff]` | Renders one screen to a PNG and exits. |

Unhandled errors are shown as a plain message and written in full to `error.log` next to the `.exe`.

---

## Troubleshooting

- **"Cannot connect to the database"** – make sure LocalDB is installed. In a command prompt run `sqllocaldb info`; if `MSSQLLocalDB` is missing, run `sqllocaldb create MSSQLLocalDB` then `sqllocaldb start MSSQLLocalDB`.
- **Missing images** – the `Assets/Images` files must be copied to the output folder. Rebuild the solution.
- **Starting over with a clean database** – delete `LittleEresesDB` in SQL Server Object Explorer (Visual Studio) and run the app again. *This erases all data, so back it up first.*

---

## License

Developed as an academic capstone project for Little Erese's Aesthetics and Spa. All rights reserved by the authors.
