using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class Dimensions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "parentid",
                table: "legalentities",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "dimensionvalues",
                table: "jobassignments",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<Guid>(
                name: "functionalmanagerid",
                table: "jobassignments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "functionalmanagerid",
                table: "employees",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "dimensions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "citext", maxLength: 500, nullable: true),
                    isrequired = table.Column<bool>(type: "boolean", nullable: false),
                    injournal = table.Column<bool>(type: "boolean", nullable: false),
                    order = table.Column<int>(type: "integer", nullable: false),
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
                    table.PrimaryKey("PK_dimensions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "dimensionvalues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    dimensionid = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    parentid = table.Column<Guid>(type: "uuid", nullable: true),
                    externalcode = table.Column<string>(type: "citext", maxLength: 50, nullable: true),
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
                    table.PrimaryKey("PK_dimensionvalues", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "employeedimensionvalues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    dimensionid = table.Column<Guid>(type: "uuid", nullable: false),
                    dimensionvalueid = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("PK_employeedimensionvalues", x => x.id);
                    table.ForeignKey(
                        name: "FK_employeedimensionvalues_employees_employeeid",
                        column: x => x.employeeid,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "regions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    parentid = table.Column<Guid>(type: "uuid", nullable: true),
                    countrycodes = table.Column<string>(type: "text", nullable: false),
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
                    table.PrimaryKey("PK_regions", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_employees_tenantid_functionalmanagerid",
                table: "employees",
                columns: new[] { "tenantid", "functionalmanagerid" });

            migrationBuilder.CreateIndex(
                name: "IX_dimensions_tenantid",
                table: "dimensions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_dimensions_tenantid_code",
                table: "dimensions",
                columns: new[] { "tenantid", "code" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_dimensionvalues_tenantid",
                table: "dimensionvalues",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_dimensionvalues_tenantid_dimensionid_code",
                table: "dimensionvalues",
                columns: new[] { "tenantid", "dimensionid", "code" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_employeedimensionvalues_employeeid_dimensionid",
                table: "employeedimensionvalues",
                columns: new[] { "employeeid", "dimensionid" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_employeedimensionvalues_tenantid",
                table: "employeedimensionvalues",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_employeedimensionvalues_tenantid_dimensionid_dimensionvalue~",
                table: "employeedimensionvalues",
                columns: new[] { "tenantid", "dimensionid", "dimensionvalueid" });

            migrationBuilder.CreateIndex(
                name: "IX_regions_tenantid",
                table: "regions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_regions_tenantid_code",
                table: "regions",
                columns: new[] { "tenantid", "code" },
                unique: true,
                filter: "isdeleted = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dimensions");

            migrationBuilder.DropTable(
                name: "dimensionvalues");

            migrationBuilder.DropTable(
                name: "employeedimensionvalues");

            migrationBuilder.DropTable(
                name: "regions");

            migrationBuilder.DropIndex(
                name: "IX_employees_tenantid_functionalmanagerid",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "parentid",
                table: "legalentities");

            migrationBuilder.DropColumn(
                name: "dimensionvalues",
                table: "jobassignments");

            migrationBuilder.DropColumn(
                name: "functionalmanagerid",
                table: "jobassignments");

            migrationBuilder.DropColumn(
                name: "functionalmanagerid",
                table: "employees");
        }
    }
}
