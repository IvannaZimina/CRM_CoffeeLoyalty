# CoffeeLoyalty CRM

Desktop CRM and loyalty program application for a coffee shop, built with C#, WPF, MVVM, Entity Framework Core, and SQLite.
CoffeeLoyalty combines customer management, loyalty cards, bonus accounting, point-of-sale operations, drink catalog management, audit logging, and data exchange in a single desktop application.

## Download

[Download CoffeeLoyalty CRM v1.0.0 for Windows (64-bit)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/releases/latest)

The application is distributed as a self-contained executable.
No separate .NET installation is required.
The SQLite database is initialized automatically on first launch.

## Table of Contents

- [Business Idea](#business-idea)
- [Target Users](#target-users)
- [Application Features](#application-features)
- [Core Business Rules](#core-business-rules)
- [Team](#team)
- [Technologies Used](#technologies-used)
- [Project Documentation](#project-documentation)
- [Project Architecture](#project-architecture)
- [Database and Data Layer](#database-and-data-layer)
- [Data Import and Export](#data-import-and-export)
- [Design Patterns and Architectural Principles](#design-patterns-and-architectural-principles)
- [WPF User Interface](#wpf-user-interface)
- [Running the Application](#running-the-application)
- [Testing and Quality Assurance](#testing-and-quality-assurance)
- [Current Limitations](#current-limitations)
- [Artificial Intelligence Usage Declaration](#artificial-intelligence-usage-declaration)
- [Application Screenshots](#application-screenshots)
- [License](#license)

## Business Idea

CoffeeLoyalty is designed for small coffee shops that need a simple customer relationship management and loyalty system.
In small establishments, loyalty programs are often missing or managed using paper stamp cards. This makes it difficult to identify regular customers, maintain purchase history, and manage loyalty rewards consistently.
The application addresses these problems by providing centralized customer records, digital loyalty cards, automated bonus calculations, and purchase management.
Important business operations are recorded in an audit log, providing traceability and accountability.
The project demonstrates how a small business workflow can be implemented using a layered software architecture with independent business logic, database infrastructure, and a desktop user interface.

**Project type:** Educational software development project.
**Development status:** The main application functionality, database infrastructure, operational screens, administrative screens, and unified WPF interface are implemented.

## Target Users

The application supports two employee roles.

| Functionality | Cashier | Manager |
|---|:---:|:---:|
| Sign in and sign out | Yes | Yes |
| Process purchases | Yes | Yes |
| Register customers | Yes | Yes |
| Search and view customers | Yes | Yes |
| View loyalty cards and bonus balances | Yes | Yes |
| Activate or block loyalty cards | Yes | Yes |
| Issue additional loyalty cards | No | Yes |
| Edit and deactivate customers | No | Yes |
| Manage the drink catalog | No | Yes |
| View audit logs | No | Yes |
| Import and export CSV data | No | Yes |
| View application settings | No | Yes |

Role-based restrictions are enforced in the presentation layer and the relevant service operations.

## Application Features

### Authentication and Navigation

- Employee authentication with Cashier and Manager roles.
- Manager password validation.
- Employee session management.
- Role-based navigation and command availability.
- Safe logout and session state cleanup.
- Centralized application shell.

### Customers and Loyalty Cards

- Customer registration, search, and profile management.
- Automatic customer list loading.
- Debounced customer search.
- Customer activation status and loyalty category presentation.
- Bonus balance and loyalty card information.
- Loyalty card issuance, activation, and blocking.
- Manager-only customer editing and deactivation.

### Point of Sale (POS)

- Customer identification by loyalty card number.
- Support for registered customers and walk-in purchases.
- Active drink catalog with category filtering.
- Shopping cart with adjustable quantities.
- Automatic order total calculation.
- Bonus redemption with balance and order limits.
- Transactional checkout.
- Purchase confirmation with purchased items, payment amount, and loyalty information.

Changes to the drink catalog are synchronized with the POS menu and unfinished cart.

### Drink Catalog Management

- Creation and editing of drinks.
- Drink name, type, price, image, and availability management.
- Activation and deactivation instead of physical deletion.
- Instant search and drink type filtering.
- Modal drink editor with validation and image preview.
- Persistent local storage for custom drink images.

### Audit Logs

- Centralized recording of important business operations.
- Employee, object, action, and timestamp information.
- Date-range filtering.
- Grouped action type filters.
- Readable action labels and corresponding icons.
- Support for historical and unrecognized audit event types.

### Import and Export

- Manager-only CSV data exchange.
- Category-based export and import.
- File validation before database modification.
- Import summary and explicit confirmation.
- Record conflict and duplicate detection.
- Transactional import with audit logging.

### Settings

The read-only settings section displays:

- Current employee session.
- Application version and storage information.
- Current loyalty calculation rules.
- Planned loyalty category thresholds.

Settings do not modify business rules or database configuration.

## Core Business Rules

The application enforces the following business rules:

1. Loyalty bonuses can be earned and redeemed only by an active customer with an active loyalty card.
2. Blocked or inactive loyalty cards cannot authorize bonus operations.
3. Customer bonus balances cannot become negative.
4. Redeemed bonuses cannot exceed the available balance or the order amount.
5. Only active drinks with valid prices can be included in a purchase.
6. Authoritative drink prices are retrieved from the database during checkout.
7. Walk-in purchases do not earn or redeem loyalty bonuses.
8. Purchase persistence and related balance updates are transactional.
9. Failed business operations must not leave partially committed business data.
10. Customer and drink deactivation preserves historical purchase information.

### Loyalty Calculation

| Rule | Value |
|---|---|
| Bonus accrual | 5 points per EUR 1 paid |
| Redemption rate | EUR 0.01 per point |
| Rounding | Down to whole bonus points |
| Maximum redemption | Limited by available balance and order amount |
| Walk-in purchases | No bonus accrual or redemption |

Bonus points are calculated from the payable amount after the applied bonus discount.

### Loyalty Categories

| Category | Planned total spending threshold |
|---|---|
| Basic (General) | Below EUR 50 |
| Silver | EUR 50–100 inclusive |
| Gold | Above EUR 100 |

Loyalty categories are stored in the database and displayed in the application.

Automatic category upgrades and category-specific bonus accrual rates are planned functionality and are not enabled in the current version.

All categories currently use the same bonus calculation rules.

## Team

- [Ivanna Zimina](https://github.com/IvannaZimina)
- [Arina Šiškova](https://github.com/arinashishkova)

## Technologies Used

| Area | Technologies |
|---|---|
| Programming language | C# |
| Application platform | .NET 10 |
| Desktop framework | Windows Presentation Foundation (WPF) |
| Presentation | XAML, MVVM, data binding, commands |
| Architecture | Layered architecture, Dependency Injection |
| Database | SQLite |
| Data access | Entity Framework Core 10.0.11 |
| Database configuration | Fluent API and EF Core migrations |
| Data queries | LINQ |
| Data exchange | CSV, System.Text.Json |
| UI resources | WPF Resource Dictionaries |
| Icons | Lucide.NET.Wpf |
| Typography | Segoe UI, Cormorant Garamond |
| Automated testing | xUnit, Moq, Microsoft.NET.Test.Sdk, Coverlet |
| Version control | Git and GitHub |
| Project management | GitHub Issues and GitHub Projects |
| Development environment | Visual Studio 2026 |

The EF Core and SQLite packages are contained in the Infrastructure project.
The Core project remains independent of database-specific and WPF dependencies.

## Project Documentation

Project requirements, development tasks, architectural decisions, and team workflows are maintained using GitHub Issues and GitHub Projects.

- [Core and Database Roadmap (#67)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/67)
- [WPF / UI Roadmap (#81)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/81)
- [Shared WPF Foundation (#94)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/94)
- [Operational Screens Roadmap (#96)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/96)
- [Base Documentation (#208)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/208)
- [EF Core Migration (#210)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/210)
- [Extract EF Core Persistence into Infrastructure (#212)](https://github.com/IvannaZimina/CRM_CoffeeLoyalty/issues/212)

## Project Architecture

CoffeeLoyalty uses a layered architecture that separates business logic, persistence, and presentation responsibilities.

The solution contains five projects: three application projects and two automated testing projects.

### Solution Structure

```text
CRM_CoffeeLoyalty/
│
├── CoffeeLoyalty.slnx
├── README.md
├── LICENSE
├── .gitignore
│
├── CoffeeLoyalty.Core/
│   ├── CoffeeLoyalty.Core.csproj
│   ├── DTOs/
│   ├── enums/
│   ├── helpers/
│   ├── interfaces/
│   │   ├── data/
│   │   ├── repositories/
│   │   └── services/
│   ├── models/
│   ├── resources/
│   ├── services/
│   └── validation/
│
├── CoffeeLoyalty.Infrastructure/
│   ├── CoffeeLoyalty.Infrastructure.csproj
│   ├── csv/
│   ├── data/
│   │   └── migrations/
│   └── repositories/
│
├── CoffeeLoyalty.WPF/
│   ├── CoffeeLoyalty.WPF.csproj
│   ├── App.xaml
│   ├── App.xaml.cs
│   ├── MainWindow.xaml
│   ├── MainWindow.xaml.cs
│   ├── AssemblyInfo.cs
│   ├── assets/
│   │   ├── fonts/
│   │   └── images/
│   │       ├── branding/
│   │       └── drinks/
│   ├── commands/
│   ├── converters/
│   ├── helpers/
│   ├── resources/
│   ├── viewModels/
│   └── views/
│       ├── audit/
│       │   └── components/
│       ├── auth/
│       ├── cashier/
│       │   └── components/
│       ├── customers/
│       │   └── components/
│       ├── dialogs/
│       ├── manager/
│       │   └── components/
│       ├── navigation/
│       ├── settings/
│       │   └── components/
│       ├── shared/
│       ├── transfer/
│       │   └── components/
│       ├── ImportExportView.xaml
│       ├── LogsView.xaml
│       └── SettingsView.xaml
│
├── CoffeeLoyalty.Core.Tests/
│   ├── CoffeeLoyalty.Core.Tests.csproj
│   └── *.cs
│
└── CoffeeLoyalty.WPF.Tests/
    ├── CoffeeLoyalty.WPF.Tests.csproj
    ├── Converters/
    └── ViewModels/
```

The tree shows the main source structure. Build output, temporary files, generated test results, and user-specific IDE configuration files are excluded.

### Project Dependencies

The arrows indicate project reference direction.

```mermaid
flowchart TD
    WPF[CoffeeLoyalty.WPF]
    Core[CoffeeLoyalty.Core]
    Infrastructure[CoffeeLoyalty.Infrastructure]
    CoreTests[CoffeeLoyalty.Core.Tests]
    WpfTests[CoffeeLoyalty.WPF.Tests]

    WPF --> Core
    WPF --> Infrastructure
    Infrastructure --> Core
    CoreTests --> Core
    CoreTests --> Infrastructure
    WpfTests --> WPF
    WpfTests --> Core
```

### CoffeeLoyalty.Core

The Core project contains business entities, application rules, service implementations, validation, and provider-independent contracts.

| Directory | Responsibility |
|---|---|
| `models/` | Domain entities and business data structures. |
| `DTOs/` | Operation results, purchase requests, purchase results, and data transfer models. |
| `interfaces/data/` | Database transaction contracts. |
| `interfaces/repositories/` | Repository interfaces. |
| `interfaces/services/` | Application service interfaces. |
| `services/` | Authentication, customers, drinks, purchases, bonuses, logging, and data transfer. |
| `validation/` | Input validation and password hashing. |
| `helpers/` | Shared business calculations. |
| `enums/` | Employee roles and audit action types. |
| `resources/` | Shared application text and messages. |

Core does not depend on Infrastructure, SQLite, EF Core, or WPF.

### CoffeeLoyalty.Infrastructure

The Infrastructure project implements persistence and external data exchange.

| Directory | Responsibility |
|---|---|
| `data/` | Database context, initialization, seed data, context factories, and transactions. |
| `data/migrations/` | EF Core migrations and model snapshot. |
| `repositories/` | EF Core implementations of Core repository interfaces. |
| `csv/` | CSV parsing, serialization, validation, import, and export. |

Infrastructure depends on Core and implements its persistence and data exchange contracts.

### CoffeeLoyalty.WPF

The WPF project represents the presentation layer.

| Directory | Responsibility |
|---|---|
| `views/` | Windows, application views, reusable controls, and dialogs. |
| `viewModels/` | Presentation state, commands, and service coordination. |
| `commands/` | Synchronous and asynchronous command implementations. |
| `converters/` | Data binding and presentation conversions. |
| `helpers/` | Dialog services, image storage, and UI-specific behavior. |
| `resources/` | Shared styles, control templates, colors, and typography. |
| `assets/` | Branding images, drink images, and fonts. |

`App.xaml.cs` acts as the composition root, connecting service interfaces to their implementations and coordinating application startup and employee sessions.

`MainWindow` provides the persistent application shell. `MainViewModel` manages navigation, permissions, and active section state.

### Test Projects

- **CoffeeLoyalty.Core.Tests** tests business services, domain rules, repository implementations, database operations, migrations, and transactions.
- **CoffeeLoyalty.WPF.Tests** tests ViewModels, converters, commands, navigation, presentation state, and operational workflows.

### Application Interaction

```mermaid
flowchart TD
    User[Employee]
    View[WPF View / XAML]
    VM[ViewModel]
    Services[Core Services]
    Interfaces[Repository Interfaces]
    Repositories[EF Core Repositories]
    Context[CoffeeLoyaltyDbContext]
    DB[(SQLite Database)]

    User --> View
    View <-->|Data Binding and Commands| VM
    VM -->|Service Interfaces| Services
    Services --> Interfaces
    Interfaces -->|Runtime Implementation| Repositories
    Repositories --> Context
    Context <--> DB
    Services -->|Operation Results| VM
```

The presentation layer delegates business operations to services. Services perform authorization, validation, and business calculations, while Infrastructure handles persistence.

The result of each operation is returned to the ViewModel and represented in the interface.

### Purchase Processing Workflow

```mermaid
sequenceDiagram
    actor Employee
    participant UI as POS View
    participant VM as CashierViewModel
    participant Core as PurchaseService
    participant Infra as EF Core Infrastructure
    participant DB as SQLite

    Employee->>UI: Confirm purchase
    UI->>VM: CheckoutCommand
    VM->>Core: PurchaseRequest
    Core->>Core: Validate employee session and request
    Core->>Infra: Begin transaction
    Infra->>DB: Read required records
    DB-->>Infra: Customer and drink data
    Infra-->>Core: Required business data
    Core->>Core: Validate cart and calculate payment and bonuses

    alt Valid purchase
        Core->>Infra: Save purchase and related updates
        Infra->>DB: Persist and commit
        DB-->>Infra: Success
        Infra-->>Core: Committed transaction
        Core-->>VM: Successful PurchaseResult
        VM-->>UI: Reset cart and display confirmation
    else Failed purchase
        Core->>Infra: Roll back transaction
        Infra->>DB: Rollback
        Core-->>VM: Failed OperationResult
        VM-->>UI: Display error message
    end
```

Purchase confirmation displays the completed transaction result.
Closing the confirmation dialog does not repeat the purchase.

## Database and Data Layer

The application uses SQLite with Entity Framework Core.
The relational model is defined in `CoffeeLoyaltyDbContext` using Fluent API.
Entity mappings specify database tables, columns, primary keys, foreign keys, relationships, indexes, constraints, and value conversions.

### Database Tables

| Table | Responsibility |
|---|---|
| `CATEGORIES` | Loyalty categories. |
| `CUSTOMERS` | Customer profiles, category, status, and bonus balance. |
| `CARDS` | Customer loyalty cards and their status. |
| `DRINKS` | Drink catalog, prices, types, images, and availability. |
| `EMPLOYEES` | Employee accounts and authentication data. |
| `PURCHASES` | Purchase headers, employee, optional loyalty card, totals, and bonuses. |
| `PURCHASE_ITEM` | Purchased drinks, quantities, and recorded unit prices. |
| `USER_DRINK` | Per-card and per-drink counters. |
| `LOGS` | Audit events and related object information. |

### Main Entity Relationships

```mermaid
erDiagram
    CATEGORIES ||--o{ CUSTOMERS : categorizes
    CUSTOMERS ||--o{ CARDS : owns
    EMPLOYEES ||--o{ PURCHASES : processes
    CARDS o|--o{ PURCHASES : identifies
    PURCHASES ||--o{ PURCHASE_ITEM : contains
    DRINKS ||--o{ PURCHASE_ITEM : references
    CARDS ||--o{ USER_DRINK : tracks
    DRINKS ||--o{ USER_DRINK : counts
```

Audit events additionally contain action types, employee and object information, descriptions, and timestamps.

### Database Initialization

Database initialization is coordinated by `DatabaseInitializer` and `SeedDataFactory`.
At startup, the application:
- Applies pending EF Core migrations.
- Inserts missing reference data and employee accounts.
- Adds demonstration business records only to an empty database.
- Preserves existing business data during subsequent application starts.

| Migration | Purpose |
|---|---|
| `20261221090723_InitialCreate` | Creates the initial database schema. |
| `20261226202614_NormalizeDrinkCatalog` | Normalizes legacy Estonian drink names and categories to English. |

The drink catalog migration preserves existing record identifiers, prices, purchase history, and related data.
Matching duplicate seed records are deactivated rather than physically deleted.
New databases are initialized with English drink names and categories.

### Local Database Storage

The current database file is `coffeeloyalty-ef.db`.
For a standard Debug build, it is located at:

```text
CoffeeLoyalty.WPF/bin/Debug/net10.0-windows/coffeeloyalty-ef.db
```

The former ADO.NET database file is not automatically converted or overwritten.
Legacy schemas without EF Core migration history are rejected by the database initializer.

### Drink Image Storage

Packaged drink images are stored in:

```text
CoffeeLoyalty.WPF/assets/images/drinks/
```

Additional drink images selected by the Manager are validated and copied to:

```text
%LOCALAPPDATA%/CoffeeLoyalty/images/drinks/
```

`DrinkImageStorage` manages local image files.
`DrinkImageConverter` resolves packaged and local images and provides a default image when the requested image is unavailable.
The same image handling is used by the drink catalog, POS menu, cart, and purchase confirmation dialog.

## Data Import and Export

CSV import and export are implemented through the `ICsvTransferService` contract in Core and its implementation in Infrastructure.
The WPF manager interface provides category selection, file selection, validation, export results, import summaries, and confirmation.

### Supported CSV Categories

| Category | Supported Import Operations |
|---|---|
| Drinks | Insert and update drink records. |
| Customers | Insert and update customer records. |
| Loyalty cards | Issue new cards and update card status. |
| Purchases | Append complete historical purchase records. |
| Audit logs | Append historical audit events. |

CSV export uses UTF-8 with BOM, semicolon-separated fields, and decimal commas.
Import supports semicolon-separated and comma-separated files, quoted fields, and supported decimal formats.

### CSV Data Integrity

- Validation is performed before import writes.
- Record identifiers and version values are checked where applicable.
- Duplicate records, invalid references, and conflicting identifiers are detected.
- Importing a changed or stale file requires a new validation.
- Missing CSV rows do not delete existing database records.
- Import and its local audit entry are committed in one transaction.
- Historical purchases are imported without repeating checkout or applying bonus changes.
- Imported audit events are identified with an imported-data marker.

CSV is a selective data exchange format rather than a complete database backup.

### Legacy JSON Support

`DataTransferService` provides Manager-only JSON export, validation, and transactional import at the Core service level.
The legacy JSON service supports importing validated drinks, customers, and loyalty cards.
Purchase and audit history contained in the JSON payload are ignored during import with an appropriate warning.
The current WPF data exchange interface uses CSV.

## Design Patterns and Architectural Principles

| Pattern or Principle | Application |
|---|---|
| Layered Architecture | Separation of Core, Infrastructure, and WPF. |
| MVVM | Separation of UI markup, presentation state, and domain models. |
| Repository Pattern | Provider-independent data access contracts. |
| Service Layer | Centralized business operations and validation. |
| Dependency Injection | Constructor-based dependency management. |
| Dependency Inversion | Services depend on abstractions rather than persistence implementations. |
| Factory Pattern | Creation of database contexts and transactions. |
| Command Pattern | User action execution through WPF commands. |
| Observer Pattern | UI updates through property change notifications. |
| DTO Pattern | Structured communication between application layers. |
| Separation of Concerns | Independent business, persistence, and presentation responsibilities. |

### Database Context and Transaction Factories

- `CoffeeLoyaltyDbContextFactory` creates short-lived database contexts.
- `CoffeeLoyaltyDesignTimeDbContextFactory` supports EF Core migration tooling.
- `ExternalTransactionDbContextFactory` supports repository operations within an existing connection and transaction.
- `EfTransactionFactory` implements provider-independent transaction contracts.

Business services coordinate transaction boundaries, while Infrastructure manages database-specific commit, rollback, and disposal behavior.

### MVVM and Dependency Injection

Views describe the interface using XAML.
ViewModels expose presentation state and commands through data binding and property change notifications.
Service dependencies are supplied through constructors.
`RelayCommand` and `AsyncRelayCommand` connect user actions to ViewModel operations and control action availability.
Business rules, database access, authorization, and authoritative purchase calculations remain outside the views.
Code-behind is limited to presentation-related behavior and window or control lifecycle management.

## WPF User Interface

The interface uses a consistent coffee-inspired visual identity with shared colors, typography, icons, tables, cards, buttons, input controls, and window styles.
All main application sections use a common navigation shell and reusable section headers.

### Application Views

| View | Responsibility |
|---|---|
| `LoginWindow` | Employee authentication and role selection. |
| `MainWindow` | Application shell and active content presentation. |
| `NavigationView` | Role-based sidebar navigation. |
| `CashierView` | POS purchase workflow. |
| `CustomersView` | Customer and loyalty card management. |
| `DrinksView` | Manager drink catalog management. |
| `LogsView` | Audit log presentation and filtering. |
| `ImportExportView` | CSV import and export. |
| `SettingsView` | Read-only application and loyalty information. |

### Dialog Windows

| Dialog | Responsibility |
|---|---|
| `CustomerDialogWindow` | Customer creation and editing. |
| `DrinkDialogWindow` | Drink creation, editing, and image selection. |
| `PurchaseConfirmationView` | Completed purchase details and loyalty summary. |
| `MessageDialogWindow` | Confirmation, information, warning, and error messages. |

Dialogs maintain separate presentation state where required and reuse shared application styles.
Confirmation dialogs default to the non-destructive response.

### Reusable Presentation Components

Large application views are divided into reusable controls.

| Section | Components |
|---|---|
| POS | `CustomerPanel`, `DrinkMenuPanel`, `CartPanel` |
| Customers | `CustomerSearchPanel`, `CustomerListPanel`, `CustomerDetailsPanel`, `LoyaltyCardsPanel` |
| Drinks | `DrinkToolbar`, `DrinkCatalogTable` |
| Audit logs | `AuditDateFilters`, `AuditActionFilterPicker`, `AuditLogTable` |
| Import / Export | `CsvExportPanel`, `CsvImportPanel` |
| Settings | `SessionInfoPanel`, `ApplicationInfoPanel`, `LoyaltyRulesPanel`, `PlannedTiersPanel` |
| Shared | `SectionHeader`, `AccentTitle` |

Components within a section reuse the corresponding ViewModel through data binding and inherited DataContext.
This separation improves readability, maintainability, and consistency without duplicating business logic.

### Shared WPF Resources

`CoffeeTheme.xaml` centralizes the resource dictionaries used throughout the application.

All resource dictionaries are located in `CoffeeLoyalty.WPF/resources/`.

| Resource Dictionary | Responsibility |
|---|---|
| `CoffeeTheme.xaml` | Centralized theme composition. |
| `Colors.xaml` | Application color palette. |
| `Brushes.xaml` | Reusable color brushes. |
| `Typography.xaml` | Font families, text sizes, and text styles. |
| `Buttons.xaml` | Primary, secondary, and reusable button styles. |
| `Inputs.xaml` | Text and password input styles. |
| `ComboBoxes.xaml` | Dropdown and selection control styles. |
| `ChoiceControls.xaml` | CheckBox, RadioButton, and related selection controls. |
| `DatePickers.xaml` | Date picker and calendar templates. |
| `Tables.xaml` | DataGrid frames, rows, cells, and column headers. |
| `Cards.xaml` | Reusable card and panel styles. |
| `ScrollBars.xaml` | Shared auto-hiding scrollbar styles. |
| `ToolTips.xaml` | Consistent tooltip appearance. |
| `Windows.xaml` | Shared window chrome and title bar styles. |
| `Patterns.xaml` | Decorative background patterns. |
| `LoyaltyTierBadge.xaml` | Loyalty category badge presentation. |
| `CustomerPresentation.xaml` | Customer and loyalty presentation styles. |
| `AuditLogPresentation.xaml` | Audit action presentation resources. |
| `CsvPanels.xaml` | Import and export panel styles. |
| `SettingsPresentation.xaml` | Settings section styles. |

Native WPF controls retain keyboard interaction, selection, scrolling, and validation behavior.
Application text is centralized in `CoreResources.resx`.

### Typography

The application uses centralized typography resources to maintain visual consistency across all windows, views, and dialogs.

| Text Element | Standard |
|---|---|
| Primary font family | Segoe UI |
| Accent font family | Cormorant Garamond |
| Main page headings | Existing branded heading style |
| Dialog headings | Shared dialog heading style |
| Section subheadings | 18 |
| Body text | 16 |
| Buttons and input controls | 16 |
| Table content and standard labels | 16 |

Font sizes are defined in WPF device-independent units.
Typography, colors, and reusable presentation styles are managed through shared resources instead of repeated local definitions.
The original branded heading design is preserved.

## Running the Application

### Requirements

- Windows.
- .NET 10 SDK.
- Visual Studio 2026 with the .NET desktop development workload.
Open `CoffeeLoyalty.slnx`, select `CoffeeLoyalty.WPF` as the startup project, and run the application.
Alternatively, run from the repository root:

```powershell
dotnet run --project CoffeeLoyalty.WPF/CoffeeLoyalty.WPF.csproj
```

The local SQLite database is initialized automatically during application startup.

### Demonstration Accounts

| Role | Seeded Account | Sign-in Password |
|---|---|---|
| Manager | `manager` | `ChangeMe!Manager123` |
| Cashier | `cashier` | No password entry required at sign-in |

The Cashier account contains seeded authentication data, but the current sign-in workflow does not require the cashier to enter a password.
The demonstration accounts and simplified authentication policy are intended for educational use only.

## Testing and Quality Assurance

The solution contains automated unit, integration, and presentation-layer tests.

### Test Coverage Areas

**Core and Infrastructure:**

- Authentication and employee sessions.
- Service authorization and validation.
- Customer and loyalty card operations.
- Drink catalog operations.
- Bonus calculation and redemption.
- Purchase processing and transaction rollback.
- Repository operations and database constraints.
- EF Core mappings, migrations, and initialization.
- Drink catalog data migration, duplicate handling, and existing record preservation.
- Audit logging.
- CSV import and export.
- JSON data transfer.

**WPF:**

- ViewModel state and commands.
- Navigation and role-based permissions.
- Customer search and loyalty card presentation.
- Drink catalog management and filtering.
- POS cart and bonus redemption behavior.
- Catalog synchronization.
- Purchase confirmation.
- Audit log presentation and filters.
- CSV transfer presentation.
- Read-only settings.
- Value converters and image fallback.

Integration tests use isolated SQLite databases and EF Core migrations.

### Latest Automated Test Results

**Verification date: 26 December 2026**

| Test Project | Passed | Failed | Skipped |
|---|---:|---:|---:|
| CoffeeLoyalty.Core.Tests | 246 | 0 | 0 |
| CoffeeLoyalty.WPF.Tests | 438 | 0 | 0 |
| **Total** | **684** | **0** | **0** |

**Result: All 684 automated tests passed successfully.**

Verification command:

```powershell
dotnet test --no-restore --verbosity quiet
```

The complete test suite can also be executed with:

```powershell
dotnet test
```

### Manual Verification

Manual application checks complement the automated test suite.
The main areas checked during development include:
- Cashier and Manager sign-in.
- Role-based navigation.
- Customer search and presentation.
- Drink catalog management.
- POS calculations and purchase processing.
- Purchase confirmation.
- Administrative screens.
- Shared interface components and visual consistency.

## Current Limitations

The application is intended for educational use and local desktop operation.
The following limitations are intentional in the current version:
- Local SQLite storage without cloud synchronization.
- Simplified employee authentication policy.
- Fixed loyalty bonus calculation rules.
- No automatic loyalty category upgrades.
- Read-only application settings.
- Local storage of user-selected drink images.
- No automatic cleanup of unused custom image files.
- CSV data exchange instead of a complete backup and recovery system.
- No automatic migration of legacy ADO.NET databases.

These limitations define the scope of the current application and provide possible directions for future development.

## Artificial Intelligence (AI) Usage Declaration

While developing this project, we used artificial intelligence (ChatGPT, GitHub Copilot) as architectural and technical support assistants. They were used for:
- Task analysis & action planning: Structuring requirements and defining the project architecture.
- OOP principles & code refinement: Applying SOLID principles, abstractions, and design patterns.
- Validation & business logic: Discussing input validation, authorization, and loyalty rules.
- Asynchronous programming: Discussing task execution, cancellation, and error handling.
- Testing: Assisting with automated tests, debugging, and regression analysis.
- Documentation: Refining README.md, architectural diagrams, and code comments.

## Application Screenshots

<img width="1339" height="879" alt="image" src="https://github.com/user-attachments/assets/a30996b2-5bcd-4e9c-9d65-3f1659ed9b54" />
<img width="1586" height="925" alt="image" src="https://github.com/user-attachments/assets/8935e0c0-7818-4983-aa0a-cf447dcdd6d5" />
<img width="1590" height="929" alt="image" src="https://github.com/user-attachments/assets/bc0257d8-58cc-4849-a6b9-561ca2b69b3a" />
<img width="1587" height="924" alt="image" src="https://github.com/user-attachments/assets/46fd28ab-ee3f-4b48-a3e8-6bb79e573b50" />
<img width="1590" height="928" alt="image" src="https://github.com/user-attachments/assets/71f4a13c-2f26-4710-b19d-3b1b51e6764e" />
<img width="1589" height="928" alt="image" src="https://github.com/user-attachments/assets/acf77f14-8e72-43a0-a68c-5ab867defa8d" />
<img width="1589" height="927" alt="image" src="https://github.com/user-attachments/assets/24fe4dcc-5274-462e-b913-d10ec7a786f5" />
<img width="1590" height="926" alt="image" src="https://github.com/user-attachments/assets/6b960e81-9f8f-48a3-87cf-b90d6b0a2c3d" />
<img width="1591" height="925" alt="image" src="https://github.com/user-attachments/assets/26b1b875-4b92-48df-9ab2-2f6d905a1821" />

## License

See the [LICENSE](LICENSE) file for project licensing information.
