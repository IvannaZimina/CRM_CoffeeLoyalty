using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeeLoyalty.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CATEGORIES",
                columns: table => new
                {
                    categoryID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    categoryName = table.Column<string>(type: "TEXT", nullable: false),
                    bonusAccrualRate = table.Column<double>(type: "REAL", nullable: false, defaultValue: 0.0),
                    upgradeThreshold = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CATEGORIES", x => x.categoryID);
                    table.CheckConstraint("CK_CATEGORIES_Name", "length(trim(categoryName)) > 0");
                    table.CheckConstraint("CK_CATEGORIES_Rate", "bonusAccrualRate >= 0");
                    table.CheckConstraint("CK_CATEGORIES_Threshold", "upgradeThreshold >= 0");
                });

            migrationBuilder.CreateTable(
                name: "DRINKS",
                columns: table => new
                {
                    drinkID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    drinkName = table.Column<string>(type: "TEXT", nullable: false),
                    drinkPrice = table.Column<double>(type: "REAL", nullable: false),
                    isActive = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true),
                    drinkType = table.Column<string>(type: "TEXT", nullable: false),
                    drinkImageLink = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DRINKS", x => x.drinkID);
                    table.CheckConstraint("CK_DRINKS_Active", "isActive IN (0, 1)");
                    table.CheckConstraint("CK_DRINKS_Price", "drinkPrice > 0");
                });

            migrationBuilder.CreateTable(
                name: "EMPLOYEES",
                columns: table => new
                {
                    employeeID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    employeeName = table.Column<string>(type: "TEXT", nullable: false),
                    employeeRole = table.Column<string>(type: "TEXT", nullable: false),
                    employeePassword = table.Column<string>(type: "TEXT", nullable: false),
                    isActive = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EMPLOYEES", x => x.employeeID);
                    table.CheckConstraint("CK_EMPLOYEES_Active", "isActive IN (0, 1)");
                    table.CheckConstraint("CK_EMPLOYEES_Role", "employeeRole IN ('Cashier', 'Manager')");
                });

            migrationBuilder.CreateTable(
                name: "CUSTOMERS",
                columns: table => new
                {
                    customerID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    categoryID = table.Column<int>(type: "INTEGER", nullable: false),
                    customerName = table.Column<string>(type: "TEXT", nullable: false),
                    bonusBalance = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    birthDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    isActive = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true),
                    timeStamp = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CUSTOMERS", x => x.customerID);
                    table.CheckConstraint("CK_CUSTOMERS_Active", "isActive IN (0, 1)");
                    table.CheckConstraint("CK_CUSTOMERS_Balance", "bonusBalance >= 0");
                    table.ForeignKey(
                        name: "FK_CUSTOMERS_CATEGORIES_categoryID",
                        column: x => x.categoryID,
                        principalTable: "CATEGORIES",
                        principalColumn: "categoryID");
                });

            migrationBuilder.CreateTable(
                name: "LOGS",
                columns: table => new
                {
                    logID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    objectID = table.Column<int>(type: "INTEGER", nullable: true),
                    employeeID = table.Column<int>(type: "INTEGER", nullable: true),
                    objectType = table.Column<string>(type: "TEXT", nullable: false),
                    actionType = table.Column<string>(type: "TEXT", nullable: false),
                    description = table.Column<string>(type: "TEXT", nullable: false),
                    timeStamp = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LOGS", x => x.logID);
                    table.CheckConstraint("CK_LOGS_ActionType", "length(trim(actionType)) > 0");
                    table.CheckConstraint("CK_LOGS_Description", "length(trim(description)) > 0");
                    table.CheckConstraint("CK_LOGS_ObjectType", "length(trim(objectType)) > 0");
                    table.CheckConstraint("CK_LOGS_Timestamp", "length(trim(timeStamp)) > 0");
                    table.ForeignKey(
                        name: "FK_LOGS_EMPLOYEES_employeeID",
                        column: x => x.employeeID,
                        principalTable: "EMPLOYEES",
                        principalColumn: "employeeID");
                });

            migrationBuilder.CreateTable(
                name: "CARDS",
                columns: table => new
                {
                    cardID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    customerID = table.Column<int>(type: "INTEGER", nullable: false),
                    isActive = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CARDS", x => x.cardID);
                    table.CheckConstraint("CK_CARDS_Active", "isActive IN (0, 1)");
                    table.ForeignKey(
                        name: "FK_CARDS_CUSTOMERS_customerID",
                        column: x => x.customerID,
                        principalTable: "CUSTOMERS",
                        principalColumn: "customerID");
                });

            migrationBuilder.CreateTable(
                name: "PURCHASES",
                columns: table => new
                {
                    purchaseID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    cardID = table.Column<int>(type: "INTEGER", nullable: true),
                    employeeID = table.Column<int>(type: "INTEGER", nullable: false),
                    totalAmount = table.Column<double>(type: "REAL", nullable: false),
                    bonusesSpent = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    bonusesEarned = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    timeStamp = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PURCHASES", x => x.purchaseID);
                    table.CheckConstraint("CK_PURCHASES_Earned", "bonusesEarned >= 0");
                    table.CheckConstraint("CK_PURCHASES_Spent", "bonusesSpent >= 0");
                    table.CheckConstraint("CK_PURCHASES_Total", "totalAmount >= 0");
                    table.ForeignKey(
                        name: "FK_PURCHASES_CARDS_cardID",
                        column: x => x.cardID,
                        principalTable: "CARDS",
                        principalColumn: "cardID");
                    table.ForeignKey(
                        name: "FK_PURCHASES_EMPLOYEES_employeeID",
                        column: x => x.employeeID,
                        principalTable: "EMPLOYEES",
                        principalColumn: "employeeID");
                });

            migrationBuilder.CreateTable(
                name: "USER_DRINK",
                columns: table => new
                {
                    userDrinkID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    cardID = table.Column<int>(type: "INTEGER", nullable: false),
                    drinkID = table.Column<int>(type: "INTEGER", nullable: false),
                    quantity = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_USER_DRINK", x => x.userDrinkID);
                    table.CheckConstraint("CK_USER_DRINK_Quantity", "quantity >= 0");
                    table.ForeignKey(
                        name: "FK_USER_DRINK_CARDS_cardID",
                        column: x => x.cardID,
                        principalTable: "CARDS",
                        principalColumn: "cardID");
                    table.ForeignKey(
                        name: "FK_USER_DRINK_DRINKS_drinkID",
                        column: x => x.drinkID,
                        principalTable: "DRINKS",
                        principalColumn: "drinkID");
                });

            migrationBuilder.CreateTable(
                name: "PURCHASE_ITEM",
                columns: table => new
                {
                    purchaseItemID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    purchaseID = table.Column<int>(type: "INTEGER", nullable: false),
                    drinkID = table.Column<int>(type: "INTEGER", nullable: false),
                    quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    unitPrice = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PURCHASE_ITEM", x => x.purchaseItemID);
                    table.CheckConstraint("CK_PURCHASE_ITEM_Price", "unitPrice >= 0");
                    table.CheckConstraint("CK_PURCHASE_ITEM_Quantity", "quantity > 0");
                    table.ForeignKey(
                        name: "FK_PURCHASE_ITEM_DRINKS_drinkID",
                        column: x => x.drinkID,
                        principalTable: "DRINKS",
                        principalColumn: "drinkID");
                    table.ForeignKey(
                        name: "FK_PURCHASE_ITEM_PURCHASES_purchaseID",
                        column: x => x.purchaseID,
                        principalTable: "PURCHASES",
                        principalColumn: "purchaseID");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CARDS_customerID",
                table: "CARDS",
                column: "customerID");

            migrationBuilder.CreateIndex(
                name: "IX_CATEGORIES_categoryName",
                table: "CATEGORIES",
                column: "categoryName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CUSTOMERS_categoryID",
                table: "CUSTOMERS",
                column: "categoryID");

            migrationBuilder.CreateIndex(
                name: "IX_EMPLOYEES_employeeName",
                table: "EMPLOYEES",
                column: "employeeName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LOGS_employeeID",
                table: "LOGS",
                column: "employeeID");

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASE_ITEM_drinkID",
                table: "PURCHASE_ITEM",
                column: "drinkID");

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASE_ITEM_purchaseID",
                table: "PURCHASE_ITEM",
                column: "purchaseID");

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASES_cardID",
                table: "PURCHASES",
                column: "cardID");

            migrationBuilder.CreateIndex(
                name: "IX_PURCHASES_employeeID",
                table: "PURCHASES",
                column: "employeeID");

            migrationBuilder.CreateIndex(
                name: "IX_USER_DRINK_cardID_drinkID",
                table: "USER_DRINK",
                columns: new[] { "cardID", "drinkID" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_USER_DRINK_drinkID",
                table: "USER_DRINK",
                column: "drinkID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LOGS");

            migrationBuilder.DropTable(
                name: "PURCHASE_ITEM");

            migrationBuilder.DropTable(
                name: "USER_DRINK");

            migrationBuilder.DropTable(
                name: "PURCHASES");

            migrationBuilder.DropTable(
                name: "DRINKS");

            migrationBuilder.DropTable(
                name: "CARDS");

            migrationBuilder.DropTable(
                name: "EMPLOYEES");

            migrationBuilder.DropTable(
                name: "CUSTOMERS");

            migrationBuilder.DropTable(
                name: "CATEGORIES");
        }
    }
}
