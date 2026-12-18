using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AppliesTo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CountryCodes",
                table: "DimensionValues",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "LegalEntityIds",
                table: "DimensionValues",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "RegionIds",
                table: "DimensionValues",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "CountryCodes",
                table: "Dimensions",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "LegalEntityIds",
                table: "Dimensions",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "RegionIds",
                table: "Dimensions",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "LegalEntityIds",
                table: "CustomFieldDefinitions",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "RegionIds",
                table: "CustomFieldDefinitions",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CountryCodes",
                table: "DimensionValues");

            migrationBuilder.DropColumn(
                name: "LegalEntityIds",
                table: "DimensionValues");

            migrationBuilder.DropColumn(
                name: "RegionIds",
                table: "DimensionValues");

            migrationBuilder.DropColumn(
                name: "CountryCodes",
                table: "Dimensions");

            migrationBuilder.DropColumn(
                name: "LegalEntityIds",
                table: "Dimensions");

            migrationBuilder.DropColumn(
                name: "RegionIds",
                table: "Dimensions");

            migrationBuilder.DropColumn(
                name: "LegalEntityIds",
                table: "CustomFieldDefinitions");

            migrationBuilder.DropColumn(
                name: "RegionIds",
                table: "CustomFieldDefinitions");
        }
    }
}
