using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class SecondaryAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "secondaryassignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: false),
                    departmentid = table.Column<Guid>(type: "uuid", nullable: true),
                    positionid = table.Column<Guid>(type: "uuid", nullable: true),
                    managerid = table.Column<Guid>(type: "uuid", nullable: true),
                    jobtitle = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    startdate = table.Column<DateOnly>(type: "date", nullable: false),
                    enddate = table.Column<DateOnly>(type: "date", nullable: true),
                    fte = table.Column<decimal>(type: "numeric(6,4)", precision: 6, scale: 4, nullable: false),
                    rechargepercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    paidbyhost = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_secondaryassignments", x => x.id);
                    table.ForeignKey(
                        name: "FK_secondaryassignments_employees_employeeid",
                        column: x => x.employeeid,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_secondaryassignments_employeeid",
                table: "secondaryassignments",
                column: "employeeid");

            migrationBuilder.CreateIndex(
                name: "IX_secondaryassignments_tenantid",
                table: "secondaryassignments",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_secondaryassignments_tenantid_legalentityid",
                table: "secondaryassignments",
                columns: new[] { "tenantid", "legalentityid" });

            migrationBuilder.CreateIndex(
                name: "IX_secondaryassignments_tenantid_managerid",
                table: "secondaryassignments",
                columns: new[] { "tenantid", "managerid" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "secondaryassignments");
        }
    }
}
