using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class GratuityAndProvisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gratuityopenings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    asofdate = table.Column<DateOnly>(type: "date", nullable: false),
                    accruedamount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    alreadypaid = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    servicefrom = table.Column<DateOnly>(type: "date", nullable: true),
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
                    table.PrimaryKey("PK_gratuityopenings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "gratuityrules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                    countrycode = table.Column<string>(type: "citext", maxLength: 2, nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: true),
                    effectivefrom = table.Column<DateOnly>(type: "date", nullable: false),
                    basecomponents = table.Column<string>(type: "text", nullable: false),
                    daybasis = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    minserviceyears = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    capmonths = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    slabs = table.Column<string>(type: "text", nullable: false),
                    resignationfactors = table.Column<string>(type: "text", nullable: false),
                    excludeunpaidleave = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("PK_gratuityrules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "provisionentries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    closing = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    movement = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "citext", maxLength: 3, nullable: false),
                    departmentid = table.Column<Guid>(type: "uuid", nullable: false),
                    costcenterid = table.Column<Guid>(type: "uuid", nullable: true),
                    basis = table.Column<string>(type: "citext", maxLength: 500, nullable: true),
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
                    table.PrimaryKey("PK_provisionentries", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_gratuityopenings_tenantid",
                table: "gratuityopenings",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_gratuityopenings_tenantid_employeeid",
                table: "gratuityopenings",
                columns: new[] { "tenantid", "employeeid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_gratuityrules_tenantid",
                table: "gratuityrules",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_gratuityrules_tenantid_countrycode_legalentityid_effectivef~",
                table: "gratuityrules",
                columns: new[] { "tenantid", "countrycode", "legalentityid", "effectivefrom" });

            migrationBuilder.CreateIndex(
                name: "IX_provisionentries_tenantid",
                table: "provisionentries",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_provisionentries_tenantid_employeeid_kind_year_month",
                table: "provisionentries",
                columns: new[] { "tenantid", "employeeid", "kind", "year", "month" });

            migrationBuilder.CreateIndex(
                name: "IX_provisionentries_tenantid_legalentityid_year_month",
                table: "provisionentries",
                columns: new[] { "tenantid", "legalentityid", "year", "month" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "gratuityopenings");

            migrationBuilder.DropTable(
                name: "gratuityrules");

            migrationBuilder.DropTable(
                name: "provisionentries");
        }
    }
}
