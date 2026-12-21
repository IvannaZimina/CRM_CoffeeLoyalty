# CoffeeLoyalty CRM

Desktop CRM and loyalty program application for a coffee shop, built with C#, WPF (MVVM), Entity Framework Core, and SQLite.

## Business Idea

CoffeeLoyalty is designed for a small coffee shop that needs a simple customer relationship
management and loyalty system. In small establishments, loyalty programs are often missing or
are managed with paper stamp cards. This makes it difficult for the owner to know who the regular
customers are, what they buy, how often they visit, and how the loyalty program affects the business.

The application stores customers, loyalty cards, bonus balances, purchases, drinks, and system
operations in one SQLite database. It applies the loyalty rules during checkout and records
important operations in an audit log. A customer provides only the minimum required information
and receives bonus points for eligible purchases.

The project is intended for educational use and demonstrates how a small business workflow can be
split into a domain and service layer, an EF Core data access layer, and a WPF presentation layer.

**Current development status:** The Core layer and its migration from ADO.NET to EF Core have been
implemented and verified with automated tests. The WPF application initializes the database at
startup, while the role-specific screens, ViewModels, navigation, and commands remain under development.

## Target Users and Problem Solved

The application supports two system roles:

- **Cashier** — searches for a customer by loyalty card number, registers a new customer when
  necessary, selects drinks, creates a purchase, and applies available bonuses.
- **Manager** — has access to cashier operations and administrative features such as customer
  management, audit logs, and JSON data import/export.

CoffeeLoyalty addresses the following problems:

- customer information is stored centrally instead of on paper cards;
- a customer can be found by entering the loyalty card number;
- drinks and quantities are recorded as purchase items;
- bonus points are calculated and redeemed according to application rules;
- customer and loyalty-card status can be managed;
- invalid operations are rejected without corrupting customer state;
- important successful and failed operations can be reviewed in the log;
- selected business data can be exported or transferred using JSON import/export.

## Main Functions and Data

The Core layer provides the following business capabilities:

- customer registration, viewing, updating, and deactivation;
- loyalty card creation, lookup, activation, and blocking;
- customer lookup by loyalty card number;
- drink menu retrieval and manager-only drink management;
- purchase creation with drink quantities and calculated totals;
- bonus accrual and redemption during checkout;
- SQLite persistence through EF Core and transactional updates;
- audit logging of authentication, customer, purchase, and data-transfer operations;
- manager-only JSON export, import validation, and transactional import.

The main business data consists of:

- **Customer** — customer ID, name, optional birth date, category, active status, and bonus balance;
- **Loyalty card** — card ID, linked customer ID, and active/blocked status;
- **Drink** — drink ID, name, type, price, image link, and active status;
- **Purchase** — employee, optional loyalty card, total amount, spent bonuses, earned bonuses,
  and creation timestamp;
- **Purchase item** — drink, quantity, and unit price captured for the purchase;
- **Log entry** — object type, action type, employee, description, object ID, and timestamp.

## Core Business Rules

The application validates the following rules:

1. Bonuses can be earned and redeemed only for an existing active customer.
2. A blocked or inactive loyalty card cannot be used for bonus operations.
3. A customer's bonus balance cannot become negative.
4. The number of redeemed bonuses cannot exceed the available balance.
5. A bonus discount cannot exceed the order amount.
6. Only active drinks with valid prices can be included in a purchase.
7. Invalid business operations must not change the customer's balance or other transactional business data; audit records may still be written.
8. Invalid authorization, checkout, customer, and data-transfer operations are reported as
   structured failures and logged where the relevant service performs the audit operation.
9. Purchase persistence and related balance updates are performed transactionally so that a
   failure can roll the operation back.

The current educational loyalty formula is fixed at five bonus points per euro of the payable
amount, rounded down to whole points. Each redeemed bonus point provides a discount of EUR 0.01.
Loyalty categories are stored in the database and can be assigned to customers, but category-specific
accrual rates and upgrade thresholds are intentionally not active in the current version.

## Team
- [Ivanna Zimina](https://github.com/IvannaZimina)
- [Arina Šiškova](https://github.com/arinashishkova)

## Technologies Used
- Programming Language: C#
- Platform: .NET 10 / WPF
- UI: XAML, data binding, commands, resource dictionaries
- Architecture: MVVM
- Database: SQLite
- Data Access: Entity Framework Core (EF Core), LINQ, Fluent API, and migrations
- Version Control: Git and GitHub
- Development Environment: Visual Studio 2026 with the .NET desktop development workload and .NET 10 support

Implemented packages and project dependencies:
- `Microsoft.EntityFrameworkCore.Sqlite` 10.0.11 — EF Core SQLite provider.
- `Microsoft.EntityFrameworkCore.Design` 10.0.11 — design-time context and migration tooling.
- `Microsoft.Data.Sqlite` 10.0.11 — SQLite-specific exception handling, connection configuration,
  and shared transaction support.
- `dotnet-ef` 10.0.11 — optional CLI tool for inspecting and managing EF Core migrations.
- `Lucide.NET.Wpf` 0.1.2 — available icon library for the WPF layer.
- `System.Text.Json` — JSON serialization used by the Core data transfer service.
- xUnit, `Microsoft.NET.Test.Sdk`, and Coverlet — automated tests and code coverage support.

## Running Guide
1. Clone the repository: `https://github.com/IvannaZimina/CRM_CoffeeLoyalty.git`
2. Open the solution file (`CoffeeLoyalty.slnx`) in Visual Studio 2026 with .NET 10 support.
3. Set `CoffeeLoyalty.WPF` as the Startup Project.
4. Press `F5` or click Start to run the application.

Alternatively, run the following commands from the repository root on Windows:

```powershell
dotnet restore
dotnet build
dotnet run --project CoffeeLoyalty.WPF/CoffeeLoyalty.WPF.csproj
```

On application startup, `CoffeeLoyalty.WPF/App.xaml.cs` creates a
`CoffeeLoyaltyDbContextFactory`, runs `DatabaseInitializer` to apply pending EF Core migrations,
and invokes `SeedDataFactory` within a transaction. The main window opens only after database
initialization succeeds.

The application creates `coffeeloyalty-ef.db` in the application output directory.
For a standard Debug build, the location is
`CoffeeLoyalty.WPF/bin/Debug/net10.0-windows/coffeeloyalty-ef.db`.
Reference records are inserted when missing, and demonstration records are inserted only into an
empty database. Repeated startup preserves existing data and avoids duplicate seed records.

The previous ADO.NET database file, `coffeeloyalty.db`, is not automatically converted or overwritten.
The initializer rejects a legacy schema without EF migration history rather than attempting to
apply the initial migration over existing business tables. No manual creation of SQL tables is
required for a fresh EF Core database.

The current WPF startup opens the application shell; the role-selection and operational screens
are not yet connected.

The current seed data contains the following demonstration employee accounts:

| Role | Seeded account | Password requirement |
|---|---|---|
| Manager | `manager` | Password required; seeded password is `ChangeMe!Manager123` |
| Cashier | `cashier` | No password is checked by `AuthService` |

These credentials are for the educational project only and must be changed or moved to secure
configuration in a production application. The current authentication contract still receives an
employee name; the planned WPF role-selection screen should hide this implementation detail from
the user if employees are not to be selected by name.

## Project Documentation
Project tasks, architectural notes, and team guidelines are tracked using **GitHub Issues** and visualized on the **GitHub Projects Kanban Board**.

The Core implementation is documented below. Project-specific ER diagrams, collaboration
guidelines, business rules, and UI specifications are tracked in the related GitHub issues:

- [Core and Database Roadmap (#67)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/67)
- [WPF / UI Roadmap (#81)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/81)
- [Base Documentation (#208)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/208)
- [EF Core Migration (#210)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/210)

## Project Architecture

### 1. Core — `CoffeeLoyalty.Core`
The Core project contains the application domain and does not depend on WPF. Its main areas are:

- `models` — `Customer`, `LoyaltyCard`, `Drink`, `Purchase`, `PurchaseItem`, `Employee`,
  `CustomerCategory`, `LogEntry`, `UserDrink`, `CartItem`, and shared entity abstractions.
- `DTOs` — `PurchaseRequest`, `PurchaseResult`, `DataTransferPayloadDto`, `OperationResult`,
  and `OperationResult<T>` for passing data and operation results between layers.
- `data` — DbContext, Fluent API mappings, runtime and design-time context factories, database
  initialization, seed data, transaction support, and EF Core migrations.
- `interfaces/repositories` and `interfaces/services` — contracts that separate data access
  from business logic and make the services testable.
- `repositories` — EF Core implementations for customers, cards, categories, drinks, employees,
  purchases, purchase items, user-drink counters, and logs.
- `services` — authentication/session management, customer and card management, drinks,
  checkout, bonus calculations, logging, and JSON data transfer.
- `validation` and `helpers` — password hashing, common validation, and bonus calculation rules.

The implemented Core business rules include active customer/card checks, non-negative bonus
balances, role-based permissions, authoritative drink prices loaded from the database, and
transactional checkout. Invalid checkout and authorization operations return structured failures
and are logged where the corresponding service operation reaches the logging layer.

### 2. ViewModel — `CoffeeLoyalty.WPF/ViewModels`
The ViewModel directory is reserved for the MVVM presentation layer. The Core services already
expose the operations needed by the future ViewModels, but the WPF ViewModels and commands are
not yet implemented. In particular, role selection, navigation state, customer selection,
cart state, bonus input, and import/export commands still need to be connected to the services.

### 3. View — `CoffeeLoyalty.WPF/Views`
The intended views are:

- authentication and role selection;
- cashier checkout with customer/card lookup, drinks, cart, bonuses, and purchase completion;
- manager customer and loyalty-card management;
- manager drink menu management and settings;
- manager log viewer with optional date and action filters;
- manager JSON import/export dialogs.

The current `MainWindow.xaml` contains only an empty `Grid`, and the role-specific view files
are still placeholders. Therefore the WPF screens and navigation are documented as planned
functionality rather than completed functionality.

## Database & Data Layer
The SQLite database schema is defined by `CoffeeLoyaltyDbContext` in
`CoffeeLoyalty.Core/data/CoffeeLoyaltyDbContext.cs`. Fluent API configuration maps the domain
models to the existing table and column names and defines keys, relationships, constraints,
default values, indexes, and value conversions.

The schema is managed by EF Core migrations in `CoffeeLoyalty.Core/data/migrations/`.
The initial migration, `InitialCreate`, creates all nine business tables.
EF Core maintains its own migration history and migration lock tables.

The previous embedded SQL schema files and the manual ADO.NET connection factory have been
removed. Runtime data access uses EF Core repositories, LINQ queries, and `SaveChanges` or
`SaveChangesAsync`.

The database contains the following main tables:

| Table | Purpose |
|---|---|
| `CATEGORIES` | Loyalty categories such as Basic, Silver, and Gold. |
| `CUSTOMERS` | Customer profile, birth date, status, category, and bonus balance. |
| `CARDS` | Loyalty cards linked to customers and their active/blocked status. |
| `DRINKS` | Menu drinks, prices, type, image link, and active status. |
| `EMPLOYEES` | Seeded manager/cashier accounts and authentication data. |
| `PURCHASES` | Purchase header, employee, optional card, totals, and bonus values. |
| `PURCHASE_ITEM` | Individual drinks and quantities belonging to a purchase. |
| `USER_DRINK` | Per-card/per-drink counters used by the application. |
| `LOGS` | Audit events, action type, object information, employee, description, and timestamp. |

Foreign keys, primary keys, active-status checks, positive-price checks, and non-negative bonus
balance constraints are defined in the Fluent API mappings and applied through migrations. Customer and card deactivation is preferred
to physical deletion so that historical purchases and audit records remain consistent.

`DataTransferService` provides manager-only JSON export, import validation, and transactional
import. Version 1.0 of the payload contains an exported timestamp, drinks, customers, cards,
purchase headers, and logs. Import inserts validated drinks, customers, and cards; purchase and
log history in the payload is ignored with a warning. JSON export is not a complete database
backup or a legacy database migration mechanism.

Loyalty categories are stored and can be changed, but category-specific accrual rates and upgrade
thresholds are intentionally not active in the current educational version. The current bonus
rule is a fixed calculation of five points per one euro, subject to the checkout and balance
validation rules.

### Migration Verification

The design-time context factory allows EF Core tooling to inspect the model without starting WPF.
With `dotnet-ef` 10.0.11 installed, execute the following commands from the repository root:

```powershell
dotnet ef migrations list --project CoffeeLoyalty.Core --startup-project CoffeeLoyalty.Core
dotnet ef migrations has-pending-model-changes --project CoffeeLoyalty.Core --startup-project CoffeeLoyalty.Core
```

The current model matches the latest migration. Application startup applies pending migrations
automatically; it is not necessary to run a database update command for normal startup.

## Design Patterns and Factories

### DbContext and Context Factories

- `CoffeeLoyaltyDbContext` exposes the entity sets and defines the relational model using Fluent API.
- `CoffeeLoyaltyDbContextFactory` creates short-lived contexts configured for SQLite, with foreign
  key enforcement enabled.
- `CoffeeLoyaltyDesignTimeDbContextFactory` provides contexts for EF Core command-line tooling.
- `ExternalTransactionDbContextFactory` allows repository contexts to share the EF Core caller's
  SQLite connection and transaction without taking ownership of them.

### SeedDataFactory / DatabaseInitializer

`DatabaseInitializer` applies migrations and runs the seed factory inside a separate transaction.
`SeedDataFactory` inserts missing reference categories, drinks, and employee accounts. It adds
sample customers, cards, purchases, purchase items, user-drink rows, and logs only to an empty
database. Repeated initialization preserves existing records.

### Repository and Service Patterns

The Core uses the Repository pattern, service-layer separation, DTOs, an operation-result pattern,
and context factories. Repositories access the database through EF Core while services preserve
the business rules, authorization, validation, and audit logging.

Customer registration, checkout, and JSON import use caller-owned EF Core transactions to
coordinate writes across repositories. Repository methods enlist in the shared underlying
transaction, with the service responsible for committing or rolling back the whole operation.
The existing repository interfaces are retained where possible.

The WPF service composition and ViewModel factories have not yet been added.

## WPF UI Elements
Branding and fallback drink image resources are present under `CoffeeLoyalty.WPF/assets/images`.
The Core contains English resource strings in `resources/CoreResources.resx` for validation, service,
and startup messages, exposed through the generated `CoreResources.Designer.cs` class.
The actual role-specific WPF controls, bindings, commands, navigation, and styles still need to
be implemented and connected to the Core services.

## Verified Use Cases
The `CoffeeLoyalty.Core.Tests` project contains unit and SQLite integration tests for:

- authentication, logout, role permissions, and legacy password upgrade;
- customer and loyalty-card registration, updates, status changes, and repository operations;
- drink validation, filtering, manager permissions, and repository operations;
- cart and checkout DTO validation;
- bonus accrual, redemption, sufficient-balance checks, and final amount calculation;
- purchase, purchase-item, and user-drink persistence;
- transaction behavior and rollback-related data-transfer scenarios;
- log repository/service access, filtering, and protected log data handling;
- JSON import/export access control and validation;
- EF Core migrations, seed data, idempotent initialization, and entity mappings;
- foreign key and uniqueness constraints, legacy database protection, shared transactions,
  savepoints, rollback, and cancellation.

Integration tests use isolated SQLite database files and real EF Core migrations. The common
`EfTestDatabase` helper stores these databases under `TestResults/EF-Migrations/` within the
project and releases the connection pool before cleanup.

Run the complete Core test suite with:

```powershell
dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj
```

To display the tabular test reports, run:

```powershell
dotnet test CoffeeLoyalty.Core.Tests/CoffeeLoyalty.Core.Tests.csproj --logger "console;verbosity=detailed"
```

**EF Core migration verification (21 December 2026):**

| Check | Result |
|---|---|
| Solution build | Successful, 0 errors and 0 warnings |
| Core test cases | 198 passed, 0 failed, 0 skipped |
| Pending EF Core model changes | None |
| Legacy ADO.NET factory and embedded SQL schemas | Removed |

These tests cover the Core layer. WPF UI and full end-to-end interaction tests are not yet
included. The complete cashier and manager scenarios should be considered pending until the
WPF views and ViewModels are implemented.

## Artificial Intelligence (AI) Usage Declaration
While developing this project, AI tools (Gemini, GitHub Copilot, and ChatGPT) were used as
architectural and technical support assistants. They were used for:
- Task analysis & action planning: Breaking down course assignment requirements into structured steps and defining the Core/WPF project architecture.
- OOP principles & code refinement: Assisting in structuring abstract classes and applying polymorphism correctly.
- Validation & state management: Discussing logic for defensive input validation to protect object states from corruption.
- Asynchronous programming: Discussing task execution, cancellation, progress reporting, and error handling.
- EF Core migration: Analysing the existing data layer, configuring entity mappings, refactoring repositories and services, and adapting transaction handling.
- Testing: Developing and refining integration tests, reviewing regression results, and preparing tabular test reports.
- Documentation: Structuring and refining the README.md file and drafting professional code comments.

AI-generated proposals were integrated into the project and verified through builds and automated tests.
