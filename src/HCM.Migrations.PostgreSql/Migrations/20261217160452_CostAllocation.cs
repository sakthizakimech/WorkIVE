using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class CostAllocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "allocation",
                table: "payslips",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "dimensionvalues",
                table: "payslips",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateTable(
                name: "costallocations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    effectivefrom = table.Column<DateOnly>(type: "date", nullable: false),
                    effectiveto = table.Column<DateOnly>(type: "date", nullable: true),
                    splits = table.Column<string>(type: "text", nullable: false),
                    note = table.Column<string>(type: "citext", maxLength: 500, nullable: true),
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
                    table.PrimaryKey("PK_costallocations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "glaccountmappings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: true),
                    componentcode = table.Column<string>(type: "citext", maxLength: 50, nullable: true),
                    kind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    account = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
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
                    table.PrimaryKey("PK_glaccountmappings", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_costallocations_tenantid",
                table: "costallocations",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_costallocations_tenantid_employeeid_effectivefrom",
                table: "costallocations",
                columns: new[] { "tenantid", "employeeid", "effectivefrom" });

            migrationBuilder.CreateIndex(
                name: "IX_glaccountmappings_tenantid",
                table: "glaccountmappings",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_glaccountmappings_tenantid_legalentityid_componentcode_kind",
                table: "glaccountmappings",
                columns: new[] { "tenantid", "legalentityid", "componentcode", "kind" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "costallocations");

            migrationBuilder.DropTable(
                name: "glaccountmappings");

            migrationBuilder.DropColumn(
                name: "allocation",
                table: "payslips");

            migrationBuilder.DropColumn(
                name: "dimensionvalues",
                table: "payslips");
        }
    }
}
