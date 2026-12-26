# CoffeeLoyalty CRM

Desktop CRM and loyalty program application for a coffee shop, built with C#, WPF (MVVM), Entity Framework Core, and SQLite.

## Business Idea

CoffeeLoyalty is designed for a small coffee shop that needs a simple customer relationship
management and loyalty system. In small establishments, loyalty programs are often missing or
managed with paper stamp cards. This makes it difficult for the owner to identify regular
customers, understand their purchases, and manage loyalty rewards.

The application stores customers, loyalty cards, bonus balances, purchases, drinks, and system
operations in one SQLite database. It applies loyalty rules during checkout and records
important operations in an audit log. A customer provides only the minimum required information
and receives bonus points for eligible purchases.

The project is intended for educational use and demonstrates how a small business workflow can
be divided into an independent domain and service layer, an EF Core infrastructure layer,
and a WPF presentation layer.

**Current development status:** The Core business layer, EF Core persistence, and the main WPF
operational screens are implemented. The application supports employee authentication,
role-based navigation, customer management, drink catalog management, POS checkout, and
purchase confirmation, the audit log viewer, CSV import/export, and a read-only settings
section. The remaining work includes final end-to-end verification and UI refinement.

## Target Users and Problem Solved

The application supports two system roles:

- **Cashier** — searches for a customer by loyalty card number, registers new customers,
  selects drinks, creates purchases, and applies available bonuses.
- **Manager** — has access to cashier operations, customer editing and deactivation, and
  drink catalog management, audit logs, CSV import/export, and read-only settings.

CoffeeLoyalty replaces paper records with a centralized customer and purchase database,
applies consistent loyalty rules, maintains purchase history, and provides an audit trail
for important business operations.

## Main Functions and Data

### Implemented Application Features

- **Authentication and navigation** — role selection, Manager password validation, employee
  sessions, centralized navigation, and safe logout.
- **Customers and loyalty** — customer registration, search, customer details, loyalty card
  information, bonus balance, and Manager-only editing and deactivation.
- **Drink catalog** — Manager-only creation, editing, activation and deactivation, image
  selection, instant search, and type filtering.
- **POS checkout** — customer identification, active drink selection, cart quantities,
  bonus redemption, calculated totals, and transactional purchase processing. Walk-in
  purchases are supported. Rejected loyalty cards are displayed but cannot authorize a purchase
  with loyalty benefits.
- **Purchase confirmation** — a modal dialog displaying the committed purchase, its items,
  final amount, and applicable loyalty information.
- **Catalog synchronization** — drink catalog changes are reflected in the POS catalog
  and unfinished cart, without repeating purchase processing.

- **Administrative screens** — audit log filtering, CSV export, import validation and
  transactional import, and read-only settings showing the authenticated manager,
  current loyalty rules, application version and storage information.
- **Loyalty card management** — Cashiers and managers can block or activate a selected card. Only managers issue additional cards or edit and deactivate customer accounts.

### Business Data

- **Customer** — customer ID, name, optional birth date, category, active status, and bonus balance.
- **Loyalty card** — card ID, linked customer ID, and active/blocked status.
- **Drink** — drink ID, name, type, price, image link, and active status.
- **Purchase** — employee, optional loyalty card, total amount, spent bonuses, earned bonuses,
  and creation timestamp.
- **Purchase item** — drink, quantity, and unit price captured for the purchase.
- **Log entry** — object type, action type, employee, description, object ID, and timestamp.

## Core Business Rules

The application enforces the following rules:

1. Bonuses can be earned and redeemed only by an eligible active customer with an active
   loyalty card.
2. A blocked or inactive loyalty card cannot be used for bonus operations.
3. A customer's bonus balance cannot become negative.
4. Redeemed bonuses cannot exceed the available balance or produce a discount greater than
   the order amount.
5. Only active drinks with valid prices can be included in a purchase. The Core purchase
   service obtains authoritative drink prices from the database.
6. Purchases without a loyalty customer are supported but do not earn or redeem loyalty bonuses.
7. Invalid business operations must not change transactional business data; audit records
   may still be written.
8. Purchase persistence and related balance updates are transactional, allowing failed
   operations to be rolled back.
9. Customer and drink deactivation is preferred to physical deletion to preserve historical
   purchase data.

The current educational loyalty formula is fixed at five bonus points per euro of the payable
amount, rounded down to whole points. Each redeemed bonus point provides a discount of EUR 0.01.
Loyalty categories are stored and can be assigned to customers, but category-specific accrual
rates and upgrade thresholds are intentionally not active in the current version.
Settings displays the Core conversion rates directly; no editable settings or settings
persistence are provided in this version.

## Team

- [Ivanna Zimina](https://github.com/IvannaZimina)
- [Arina Šiškova](https://github.com/arinashishkova)

## Technologies Used

- Programming Language: C#
- Platform: .NET 10 / WPF
- UI: XAML, data binding, commands, resource dictionaries
- Architecture: layered application architecture, Repository pattern, dependency inversion,
  constructor Dependency Injection, and MVVM
- Database: SQLite
- Data Access: Entity Framework Core (EF Core), LINQ, Fluent API, and migrations
- JSON Serialization: System.Text.Json
- Icon Library: Lucide.NET.Wpf
- Testing: xUnit, Moq, Microsoft.NET.Test.Sdk, and Coverlet
- Version Control: Git and GitHub
- Development Environment: Visual Studio 2026 with the .NET desktop development workload

The EF Core and SQLite packages are located in the Infrastructure project:
`Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.EntityFrameworkCore.Design`, and
`Microsoft.Data.Sqlite` (10.0.11). Core remains independent of database-specific packages.

## Running Guide

The application requires Windows and .NET 10. Open `CoffeeLoyalty.slnx` in Visual Studio,
select `CoffeeLoyalty.WPF` as the startup project, and run the application.

Alternatively, from the repository root:

```powershell
dotnet run --project CoffeeLoyalty.WPF/CoffeeLoyalty.WPF.csproj
```

The application initializes the SQLite database and applies pending EF Core migrations at startup.
Missing reference data is seeded, and demonstration records are inserted only into an empty
database. Repeated startup preserves existing records.

The sign-in window allows selection of the Cashier or Manager role. A successful sign-in opens
the main application window with the sections permitted for that role.

The current demonstration employee accounts are:

| Role | Seeded account | Password requirement |
|---|---|---|
| Manager | `manager` | `ChangeMe!Manager123` |
| Cashier | `cashier` | No password required |

These credentials and simplified authentication rules are for the educational project only.
Production use would require secure credential configuration and an appropriate authentication
policy.

## Project Documentation

Project tasks, architectural notes, and team guidelines are tracked using **GitHub Issues**
and visualized on the **GitHub Projects Kanban Board**.

- [Core and Database Roadmap (#67)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/67)
- [WPF / UI Roadmap (#81)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/81)
- [Shared WPF Foundation (#94)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/94)
- [Operational Screens Roadmap (#96)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/96)
- [Base Documentation (#208)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/208)
- [EF Core Migration (#210)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/210)
- [Extract EF Core Persistence into Infrastructure (#212)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/212)

## Project Architecture

The solution consists of five projects. Business rules and contracts are separated from database
implementation and UI concerns.

```text
CoffeeLoyalty.slnx
├── CoffeeLoyalty.Core
│   ├── DTOs
│   ├── enums
│   ├── helpers
│   ├── interfaces
│   │   ├── data
│   │   ├── repositories
│   │   └── services
│   ├── models
│   ├── resources
│   ├── services
│   └── validation
├── CoffeeLoyalty.Infrastructure
│   ├── data
│   │   └── migrations
│   └── repositories
├── CoffeeLoyalty.WPF
│   ├── assets
│   ├── commands
│   ├── converters
│   ├── helpers
│   ├── resources
│   ├── viewModels
│   └── views
├── CoffeeLoyalty.Core.Tests
└── CoffeeLoyalty.WPF.Tests
```

Project reference direction (the arrow points to the referenced project):

```text
CoffeeLoyalty.Core            -> No project dependencies
CoffeeLoyalty.Infrastructure  -> CoffeeLoyalty.Core
CoffeeLoyalty.WPF             -> CoffeeLoyalty.Core, CoffeeLoyalty.Infrastructure
CoffeeLoyalty.Core.Tests      -> CoffeeLoyalty.Core, CoffeeLoyalty.Infrastructure
CoffeeLoyalty.WPF.Tests       -> CoffeeLoyalty.WPF, CoffeeLoyalty.Core
```

Core defines business and persistence interfaces. Infrastructure implements database access
and transaction management, while WPF uses the Core service contracts through Dependency
Injection. The test projects verify business, persistence, and presentation behavior.

### 1. Core — CoffeeLoyalty.Core

Core contains the application domain, business logic, and service contracts. It has no project
dependency on WPF or Infrastructure and no EF Core or SQLite package references.

- `models` — business entities such as Customer, LoyaltyCard, Drink, Purchase, PurchaseItem,
  Employee, CustomerCategory, LogEntry, UserDrink, and CartItem.
- `DTOs` — PurchaseRequest, PurchaseResult, DataTransferPayloadDto, and structured operation results.
- `interfaces` — repository, service, and transaction contracts.
- `services` — authentication, customers, loyalty cards, drinks, purchases, bonus calculations,
  audit logging, and JSON data transfer.
- `validation`, `helpers`, `enums`, and `resources` — shared validation, supporting logic,
  enumerations, and English application resources.

### 2. Infrastructure — CoffeeLoyalty.Infrastructure

Infrastructure implements the persistence contracts defined by Core.

- `data` — EF Core DbContext, Fluent API mappings, runtime and design-time context factories,
  database initialization, seed data, and shared transaction support.
- `data/migrations` — the initial EF Core migration and model snapshot, preserved during
  extraction into the separate Infrastructure project.
- `repositories` — nine EF Core repository implementations.
- `EfTransactionFactory` — implementation of the Core transaction factory interface,
  responsible for context and transaction lifetime, commit, rollback, and disposal.

### 3. WPF — CoffeeLoyalty.WPF

WPF is the presentation layer. The composition root in `App.xaml.cs` configures services,
initializes the database, and manages the login and main window lifecycle.

The application uses a persistent MainWindow within each authenticated employee session.
NavigationView and MainViewModel coordinate section selection and role-based access.
ContentControl and DataTemplates render the appropriate views without creating a separate
window for each application section.

LoginViewModel and MainViewModel manage authentication and navigation.
CustomersViewModel, DrinksViewModel, and CashierViewModel hold operational screen state.
Dedicated editor and purchase confirmation ViewModels keep dialog state separate from
the main screens.

CashierView contains three reusable controls: CustomerPanel, DrinkMenuPanel, and CartPanel,
which share a single CashierViewModel through DataContext inheritance.

Business rules, authorization, authoritative purchase calculations, and persistence remain
outside the views. Code-behind is limited to presentation, dialog lifecycle, and related
UI responsibilities.

### 4. Core Tests — CoffeeLoyalty.Core.Tests

Contains Core unit tests and SQLite integration tests covering business rules, service
authorization, EF Core mappings, migrations, constraints, repository operations,
transaction behavior, and service workflows.

### 5. WPF Tests — CoffeeLoyalty.WPF.Tests

Contains tests for ViewModels, commands, converters, navigation, employee session lifecycle,
dialog presentation state, POS behavior, and catalog synchronization.

## Database & Data Layer

The SQLite schema is defined by `CoffeeLoyaltyDbContext` in
`CoffeeLoyalty.Infrastructure/data/CoffeeLoyaltyDbContext.cs`.

Fluent API mappings define table and column names, keys, relationships, constraints, default
values, indexes, and value conversions. The schema is maintained through EF Core migrations.
The initial migration, `20261221090723_InitialCreate`, and its model snapshot were preserved
during the extraction of Infrastructure from Core.

| Table | Purpose |
|---|---|
| `CATEGORIES` | Loyalty categories such as Basic, Silver, and Gold. |
| `CUSTOMERS` | Customer profile, birth date, status, category, and bonus balance. |
| `CARDS` | Loyalty cards linked to customers and their active/blocked status. |
| `DRINKS` | Menu drinks, prices, type, image link, and active status. |
| `EMPLOYEES` | Employee accounts and authentication data. |
| `PURCHASES` | Purchase header, employee, optional card, totals, and bonus values. |
| `PURCHASE_ITEM` | Individual drinks and quantities belonging to a purchase. |
| `USER_DRINK` | Per-card/per-drink counters used by the application. |
| `LOGS` | Audit events, action type, object information, employee, description, and timestamp. |

Runtime persistence uses EF Core repositories, LINQ queries, and SaveChanges/SaveChangesAsync.
The application creates `coffeeloyalty-ef.db` in its output directory. In a standard Debug build,
this is `CoffeeLoyalty.WPF/bin/Debug/net10.0-windows/coffeeloyalty-ef.db`.

The former ADO.NET database file, `coffeeloyalty.db`, is not automatically converted or overwritten.
The initializer rejects a legacy schema without EF migration history.

### CSV transfer in the manager interface

1. Choose a category and select **Export Data**. Pick a regular folder in the save dialog.
2. Open the file in Excel. The export uses UTF-8 with BOM, semicolons and decimal commas.
   If necessary, choose Data → From Text/CSV. Keep the header order and save as CSV UTF-8.
   Import accepts semicolons or commas, quoted fields and decimal commas or points.
3. Choose the matching import category, browse to the saved CSV, then select **Validate file**.
   Review the counts and confirm **Import Data**. Validation stops at the first incorrect row.
   A changed file or a stale record requires a new review. Export a fresh copy after committing.
   Missing rows never delete records. Use 1 or 0 for IsActive.

| Category | Editing rules |
| --- | --- |
| Drinks | Edit name, type, price or status. Leave Id and Version blank for a new drink. Images stay local. |
| Customers | Edit name, birth date, existing category ID or status. Use yyyy-MM-dd or dd.MM.yyyy. For inserts leave Id and Version blank and BonusBalance blank or zero. |
| Loyalty cards | Edit status only. Supply an unused positive card Id, an existing active CustomerId and a blank Version to issue a card. |
| Purchases | Append complete receipts only. Keep the header identical across items. Count TotalAmount once per PurchaseId. No bonus or drink counter changes. |
| Audit logs | Append new events only. Imported descriptions carry an [Imported CSV] marker. |

The two panels below the controls show the export destination and the import review independently.
For purchases and logs, use an unedited export from a compatible database with the same IDs.
The importer checks that referenced employee, drink and loyalty card IDs exist. It cannot verify
that two independent installations assigned those numbers to the same people or products.
Keep the ISO timestamps and original IDs. A matching receipt (including its entire item set)
or event is skipped. A conflicting ID rejects the batch. Each successful import adds a local
audit entry. Importing past sales never runs checkout. The preview counts receipts, not items.

For editable categories keep both Id and Version when updating. Version is a change detector for the exported fields.
Duplicate IDs, new duplicate drink names and new customers matching a name and birth date
are rejected. Export customers again to obtain generated IDs before issuing cards.
The import and its audit entry commit together in an EF Core transaction. CSV is a selective
exchange format, not a full database backup. Keep exported customer files private.

### Legacy JSON service (Core only)

DataTransferService provides Manager-only JSON export, import validation, and transactional
import at the Core service level. Version 1.0 of the payload contains an exported timestamp,
drinks, customers, cards, purchase headers, and logs.

Import inserts validated drinks, customers, and cards. Explicit positive loyalty card IDs
are preserved; cards without an ID receive a database-generated ID. Explicit card IDs
must be unique in the file and must not exist in the destination database. They are inserted
before auto-numbered cards so generated IDs cannot consume a reserved card number.
Imported customer IDs are still remapped to new database IDs, and cards are linked to
the correct owner. Customer categories must exist in the destination database, and optional
birth dates cannot be in the future. Validation occurs before import writes, and the same
transaction rolls back all inserts if persistence fails.

Purchase and log history from the payload are ignored with a warning. JSON export is not
a complete database backup or a legacy database migration mechanism.

### Drink Images

Drink image links are optional. Packaged drink images are stored as WPF resources under
`CoffeeLoyalty.WPF/assets/images/drinks/`.

Additional images selected by the Manager are validated and copied into the local application
data directory:

```text
%LOCALAPPDATA%/CoffeeLoyalty/images/drinks/
```

DrinkImageConverter resolves supported packaged and local images, using
`default_drink.png` when an image is unavailable. The same image handling is reused in
drink management, POS, the cart, and purchase confirmation.

User-selected images are local to the computer running the application. The project does not
provide cloud image storage or synchronization. Automatic cleanup of unused local image files
is not part of the current implementation.

## Design Patterns and Factories

### DbContext and Context Factories

- CoffeeLoyaltyDbContext defines the relational model.
- CoffeeLoyaltyDbContextFactory creates short-lived SQLite contexts.
- CoffeeLoyaltyDesignTimeDbContextFactory supports EF Core migration tooling.
- ExternalTransactionDbContextFactory allows repository contexts to share an existing
  SQLite connection and transaction without taking ownership of them.

### SeedDataFactory / DatabaseInitializer

DatabaseInitializer applies migrations and runs the seed factory within a separate transaction.
SeedDataFactory inserts missing reference categories, drinks, and employee accounts, and adds
demonstration business records only to an empty database.

### Repository and Service Patterns

Core owns repository and service contracts. Infrastructure implements the repositories through
EF Core, while Core services retain business rules, authorization, validation, and audit logging.
DTOs and structured operation results separate service contracts from persistence and presentation.

### Transaction Management

Customer registration, checkout, and JSON import coordinate writes through ITransactionFactory
and IDatabaseTransaction. EfTransactionFactory implements these provider-independent contracts
in Infrastructure.

Business services determine when to commit or roll back an operation. Infrastructure manages
database-specific transaction lifetime and disposal.

### MVVM and Dependency Injection

WPF ViewModels receive existing Core services through constructor injection. RelayCommand
and AsyncRelayCommand connect user actions to presentation logic and coordinate command availability.

App.xaml.cs is the composition root and manages application startup and authenticated window
lifecycle. ViewModels remain independent of repository implementations.

## WPF UI Elements

The interface uses a coffee-inspired color palette, shared resource dictionaries, Lucide icons,
and English application resources from `CoreResources.resx`. Native operating-system dialogs
may follow the system language.

| Screen | Functionality | Status |
|---|---|---|
| Sign-in | Role selection and employee authentication. | Implemented |
| POS | Customer lookup, drink menu, cart, loyalty bonuses, and checkout. | Implemented |
| Customers | Customer search, registration, loyalty details, and Manager management actions. | Implemented |
| Drinks | Manager drink catalog management, search, filtering, and editor dialog. | Implemented |
| Purchase confirmation | Completed purchase details and loyalty summary. | Implemented |
| Logs | Manager-facing audit log viewer. | Implemented |
| Import / Export | Manager CSV export, validation and confirmed import. | Implemented |
| Settings | Manager-facing session, application and fixed loyalty rule information. | Implemented (read-only) |

A reusable SectionHeader provides consistent branding and section titles. CoffeeTheme.xaml
centralizes the merged resource dictionaries for colors, brushes, buttons, compact auto-fading
scrollbars, rounded table frames, text and password inputs, editable and selection-only ComboBoxes,
date pickers, calendars, and native rounded CheckBoxes and RadioButtons. Scrollbars overlay ordinary scroll viewers and the native DataGrid
viewport without reserving layout rows or columns, and fade completely when idle. Customer
details use the existing padding for their overlay. Native WPF controls retain keyboard,
selection, scrolling and validation behavior.
Windows.xaml provides a shared coffee-themed title bar using native WindowChrome, with
window management controls adapted to the window's resize mode. DialogHelper uses one
themed modal message window for confirmations, information, warnings and errors.
Confirmation defaults to No; Escape or closing the window never confirms an action.
Native Windows file pickers remain unchanged; startup errors have a system-message fallback
if the theme cannot load.
ChoiceControls.xaml also includes a keyboard-accessible password visibility toggle,
embedded in the manager password field. Patterns.xaml provides subtle diagonal coffee bean tiles
for page and editor backgrounds and staggered question-mark tiles for confirmation dialogs.
Cards and table surfaces remain solid for contrast.
The audit viewer shares one presentation mapping for action labels and icons across
table rows and filter options, with readable object types and single-line headers.
Unknown historical names remain visible and filterable. Tooltips retain the original
event and object keys; persisted log entries and exact filter queries are unchanged.
The action picker groups events by purpose, with expandable categories, whole-category
and exact-action filters, and separate error sections. Unrecognized historical names
remain available under Other. Category filtering uses one existing authorized audit
read (date-bounded when possible) and exact category matching in the WPF ViewModel.
No category keys are persisted or passed to Core as event names.
ToolTips.xaml applies one rounded, coffee-themed tooltip style throughout the WPF app.
Icon-bearing audit headers share a table icon style, retain the original text labels,
and provide extra width where needed. The sidebar displays the current employee role
with a user icon, while preserving the accessible role label.
Customer search uses a debounce to limit service requests, while drink search and type filtering
operate on the loaded catalog. Selecting a customer automatically loads only their loyalty cards.
Pending card results are rejected when the selection changes or the view/session ends; obsolete
queued selections are skipped without parallel Core calls. The details panel distinguishes loading,
empty and failed card reads, offers retry after failure, and restores card selection after a save.
Customer and card tables reuse the shared icon header template; compact icon-bearing actions and a
highlighted balance retain the existing manager-only write permissions and confirmations.

The POS redemption panel shows the available balance and displays a separate order
limit only when the order allows fewer points than the available balance.
The Max command enables redemption and selects the maximum calculated by Core.
Manual input remains available; Max is a one-time shortcut, so cart changes only
clamp the selected value when needed and do not silently increase it.

Catalog changes invalidate the POS catalog. When refreshed, updated drink details and prices
are applied to the unfinished cart, existing quantities are preserved for available drinks,
and unavailable drinks are removed. Checkout remains unavailable until a required refresh
succeeds.

Purchase confirmation displays the completed PurchaseResult after a successful transaction.
The cart is reset, and closing the confirmation dialog does not repeat the purchase.

## Verified Use Cases

Automated tests cover:

- employee authentication, logout, role permissions, and session lifecycle;
- customer and loyalty-card registration, updates, status changes, and repository operations;
- drink validation, Manager authorization, catalog management, and editor state;
- cart validation, bonus accrual, redemption, and checkout;
- purchase, purchase-item, and user-drink persistence;
- audit logging, protected log data, and CSV import/export validation;
- EF Core migrations, seed data, constraints, legacy database protection, and transactions;
- WPF converters, image fallback, search, filters, navigation, and command availability;
- purchase confirmation data and immutable receipt state;
- POS catalog synchronization and checkout restrictions after failed refreshes.

Integration tests use isolated SQLite database files and real EF Core migrations.

**Latest recorded regression test results:**

| Check | Result |
|---|---|
| Solution build | Successful |
| Total automated tests | 457 |
| Passed | 457 |
| Failed | 0 |
| Skipped | 0 |

The complete test suite can be run with:

```powershell
dotnet test
```

The main operational screens have also been manually exercised, including drink creation,
editing, deactivation, POS catalog synchronization, search, and purchase confirmation.
Final end-to-end verification, including persistence after restart and the remaining
administrative screens, is still pending.

## Artificial Intelligence (AI) Usage Declaration

While developing this project, AI tools (Gemini, GitHub Copilot, and ChatGPT) were used as
architectural and technical support assistants. They were used for:

- Task analysis and planning: Structuring requirements and defining the application architecture.
- OOP and code refinement: Assisting with design patterns, abstractions, and validation.
- Asynchronous programming: Discussing task execution, cancellation, operation state, and error handling.
- EF Core migration: Analysing the data layer, configuring mappings, and refactoring repositories.
- Infrastructure extraction: Separating persistence from Core and introducing transaction abstractions.
- WPF implementation: Assisting with MVVM, Dependency Injection, navigation, dialogs,
  UI styling, and reusable presentation components.
- Testing: Developing and refining Core and WPF tests and reviewing regression results.
- Visual assets: Assisting with the creation of drink images for the application.
- Documentation: Structuring and refining project documentation and code comments.

AI-generated proposals were reviewed, integrated into the project, and verified through
builds, automated testing, and manual application checks.

## Views
<img width="1157" height="705" alt="image" src="https://github.com/user-attachments/assets/2b5e39e8-aace-4744-9978-2a221a75cfb6" />
<img width="1157" height="695" alt="image" src="https://github.com/user-attachments/assets/0387d1d7-2a46-42d5-845c-5c7c27c1b333" />
<img width="1157" height="693" alt="image" src="https://github.com/user-attachments/assets/dd3d2600-1850-4c97-8f19-ad78c5db8348" />
<img width="1157" height="696" alt="image" src="https://github.com/user-attachments/assets/79f49979-589f-45ab-a8b1-978bef4ea9cf" />
<img width="1157" height="695" alt="image" src="https://github.com/user-attachments/assets/9733a39c-2a3b-4380-a1b8-9a5f377dc811" />
<img width="1157" height="694" alt="image" src="https://github.com/user-attachments/assets/07cfc349-b3d6-4fb4-82ef-ec6fa3fb35ad" />





