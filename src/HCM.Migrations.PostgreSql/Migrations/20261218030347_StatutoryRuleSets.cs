using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class StatutoryRuleSets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "statutoryrulesets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    countrycode = table.Column<string>(type: "citext", maxLength: 2, nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: true),
                    effectivefrom = table.Column<DateOnly>(type: "date", nullable: false),
                    json = table.Column<string>(type: "citext", nullable: false),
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
                    table.PrimaryKey("PK_statutoryrulesets", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_statutoryrulesets_tenantid",
                table: "statutoryrulesets",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_statutoryrulesets_tenantid_countrycode_legalentityid_effect~",
                table: "statutoryrulesets",
                columns: new[] { "tenantid", "countrycode", "legalentityid", "effectivefrom" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "statutoryrulesets");
        }
    }
}
