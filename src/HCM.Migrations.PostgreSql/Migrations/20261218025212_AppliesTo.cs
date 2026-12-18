using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class AppliesTo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "countrycodes",
                table: "dimensionvalues",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "legalentityids",
                table: "dimensionvalues",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "regionids",
                table: "dimensionvalues",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "countrycodes",
                table: "dimensions",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "legalentityids",
                table: "dimensions",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "regionids",
                table: "dimensions",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "legalentityids",
                table: "customfielddefinitions",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "regionids",
                table: "customfielddefinitions",
                type: "text",
                nullable: false,
                defaultValue: "[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "countrycodes",
                table: "dimensionvalues");

            migrationBuilder.DropColumn(
                name: "legalentityids",
                table: "dimensionvalues");

            migrationBuilder.DropColumn(
                name: "regionids",
                table: "dimensionvalues");

            migrationBuilder.DropColumn(
                name: "countrycodes",
                table: "dimensions");

            migrationBuilder.DropColumn(
                name: "legalentityids",
                table: "dimensions");

            migrationBuilder.DropColumn(
                name: "regionids",
                table: "dimensions");

            migrationBuilder.DropColumn(
                name: "legalentityids",
                table: "customfielddefinitions");

            migrationBuilder.DropColumn(
                name: "regionids",
                table: "customfielddefinitions");
        }
    }
}
