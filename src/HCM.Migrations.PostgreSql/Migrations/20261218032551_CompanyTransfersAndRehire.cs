using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class CompanyTransfersAndRehire : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "legalentityid",
                table: "payrolladjustments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "previoushiredate",
                table: "employees",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "rehirecount",
                table: "employees",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "intercompanytransfers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    fromlegalentityid = table.Column<Guid>(type: "uuid", nullable: false),
                    tolegalentityid = table.Column<Guid>(type: "uuid", nullable: false),
                    effectivedate = table.Column<DateOnly>(type: "date", nullable: false),
                    mode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    leavehandling = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    previousemployeenumber = table.Column<string>(type: "citext", maxLength: 30, nullable: false),
                    newemployeenumber = table.Column<string>(type: "citext", maxLength: 30, nullable: false),
                    settledgratuity = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    encashedleavedays = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    encashedleaveamount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    forfeitedleavedays = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    notes = table.Column<string>(type: "citext", maxLength: 500, nullable: true),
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
                    table.PrimaryKey("PK_intercompanytransfers", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_intercompanytransfers_tenantid",
                table: "intercompanytransfers",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_intercompanytransfers_tenantid_employeeid_effectivedate",
                table: "intercompanytransfers",
                columns: new[] { "tenantid", "employeeid", "effectivedate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "intercompanytransfers");

            migrationBuilder.DropColumn(
                name: "legalentityid",
                table: "payrolladjustments");

            migrationBuilder.DropColumn(
                name: "previoushiredate",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "rehirecount",
                table: "employees");
        }
    }
}
