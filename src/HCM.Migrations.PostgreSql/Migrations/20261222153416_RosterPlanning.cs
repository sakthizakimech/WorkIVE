using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class RosterPlanning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "allowanceperday",
                table: "shifts",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "isrestday",
                table: "attendancerecords",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "nightovertimeminutes",
                table: "attendancerecords",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "dutyposts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                    branchid = table.Column<Guid>(type: "uuid", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_dutyposts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rosterdays",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    daytype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    shiftid = table.Column<Guid>(type: "uuid", nullable: true),
                    postid = table.Column<Guid>(type: "uuid", nullable: true),
                    publishedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    hasdraft = table.Column<bool>(type: "boolean", nullable: false),
                    draftdaytype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    draftshiftid = table.Column<Guid>(type: "uuid", nullable: true),
                    draftpostid = table.Column<Guid>(type: "uuid", nullable: true),
                    source = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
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
                    table.PrimaryKey("PK_rosterdays", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rosterpatterns",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                    days = table.Column<string>(type: "text", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_rosterpatterns", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shiftswaps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    requesterid = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    colleagueid = table.Column<Guid>(type: "uuid", nullable: true),
                    returndate = table.Column<DateOnly>(type: "date", nullable: true),
                    reason = table.Column<string>(type: "citext", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    decisionnote = table.Column<string>(type: "citext", maxLength: 500, nullable: true),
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
                    table.PrimaryKey("PK_shiftswaps", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "staffingrules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                    shiftid = table.Column<Guid>(type: "uuid", nullable: false),
                    departmentid = table.Column<Guid>(type: "uuid", nullable: true),
                    branchid = table.Column<Guid>(type: "uuid", nullable: true),
                    postid = table.Column<Guid>(type: "uuid", nullable: true),
                    daysofweek = table.Column<string>(type: "text", nullable: false),
                    minimumstaff = table.Column<int>(type: "integer", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_staffingrules", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_dutyposts_tenantid",
                table: "dutyposts",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_dutyposts_tenantid_code",
                table: "dutyposts",
                columns: new[] { "tenantid", "code" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_rosterdays_tenantid",
                table: "rosterdays",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_rosterdays_tenantid_date",
                table: "rosterdays",
                columns: new[] { "tenantid", "date" });

            migrationBuilder.CreateIndex(
                name: "IX_rosterdays_tenantid_employeeid_date",
                table: "rosterdays",
                columns: new[] { "tenantid", "employeeid", "date" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_rosterpatterns_tenantid",
                table: "rosterpatterns",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_rosterpatterns_tenantid_code",
                table: "rosterpatterns",
                columns: new[] { "tenantid", "code" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_shiftswaps_tenantid",
                table: "shiftswaps",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_shiftswaps_tenantid_requesterid_date",
                table: "shiftswaps",
                columns: new[] { "tenantid", "requesterid", "date" });

            migrationBuilder.CreateIndex(
                name: "IX_shiftswaps_tenantid_status",
                table: "shiftswaps",
                columns: new[] { "tenantid", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_staffingrules_tenantid",
                table: "staffingrules",
                column: "tenantid");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dutyposts");

            migrationBuilder.DropTable(
                name: "rosterdays");

            migrationBuilder.DropTable(
                name: "rosterpatterns");

            migrationBuilder.DropTable(
                name: "shiftswaps");

            migrationBuilder.DropTable(
                name: "staffingrules");

            migrationBuilder.DropColumn(
                name: "allowanceperday",
                table: "shifts");

            migrationBuilder.DropColumn(
                name: "isrestday",
                table: "attendancerecords");

            migrationBuilder.DropColumn(
                name: "nightovertimeminutes",
                table: "attendancerecords");
        }
    }
}
