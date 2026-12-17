using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class TaxProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "employeetaxprofiles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    taxyear = table.Column<int>(type: "integer", nullable: false),
                    uktaxcode = table.Column<string>(type: "citext", maxLength: 16, nullable: true),
                    ukstudentloanplans = table.Column<string>(type: "citext", maxLength: 32, nullable: true),
                    indiaregime = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    indiadeclarationsjson = table.Column<string>(type: "citext", maxLength: 4000, nullable: false),
                    declarationstatus = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    reviewnote = table.Column<string>(type: "citext", maxLength: 1000, nullable: true),
                    submittedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    reviewedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    usfilingstatus = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    usdependentscredit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    usotherincome = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    usdeductions = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    usextrawithholding = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employeetaxprofiles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tenantupgrades",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenantupgrades", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_employeetaxprofiles_tenantid",
                table: "employeetaxprofiles",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_employeetaxprofiles_tenantid_employeeid_taxyear",
                table: "employeetaxprofiles",
                columns: new[] { "tenantid", "employeeid", "taxyear" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_employeetaxprofiles_tenantid_taxyear_declarationstatus",
                table: "employeetaxprofiles",
                columns: new[] { "tenantid", "taxyear", "declarationstatus" });

            migrationBuilder.CreateIndex(
                name: "IX_tenantupgrades_tenantid",
                table: "tenantupgrades",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_tenantupgrades_tenantid_key",
                table: "tenantupgrades",
                columns: new[] { "tenantid", "key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "employeetaxprofiles");

            migrationBuilder.DropTable(
                name: "tenantupgrades");
        }
    }
}
