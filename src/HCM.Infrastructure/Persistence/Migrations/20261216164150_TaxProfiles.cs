using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TaxProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EmployeeTaxProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TaxYear = table.Column<int>(type: "int", nullable: false),
                    UkTaxCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    UkStudentLoanPlans = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    IndiaRegime = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    IndiaDeclarationsJson = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    DeclarationStatus = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ReviewNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UsFilingStatus = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UsDependentsCredit = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UsOtherIncome = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UsDeductions = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UsExtraWithholding = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ModifiedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeTaxProfiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TenantUpgrades",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ModifiedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ModifiedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TenantUpgrades", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeTaxProfiles_TenantId",
                table: "EmployeeTaxProfiles",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeTaxProfiles_TenantId_EmployeeId_TaxYear",
                table: "EmployeeTaxProfiles",
                columns: new[] { "TenantId", "EmployeeId", "TaxYear" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeTaxProfiles_TenantId_TaxYear_DeclarationStatus",
                table: "EmployeeTaxProfiles",
                columns: new[] { "TenantId", "TaxYear", "DeclarationStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_TenantUpgrades_TenantId",
                table: "TenantUpgrades",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_TenantUpgrades_TenantId_Key",
                table: "TenantUpgrades",
                columns: new[] { "TenantId", "Key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmployeeTaxProfiles");

            migrationBuilder.DropTable(
                name: "TenantUpgrades");
        }
    }
}
