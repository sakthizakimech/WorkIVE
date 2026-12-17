using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class RepairJsonDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Rows that existed when these JSON columns were added got an empty string, which cannot be read as a list.
            migrationBuilder.Sql("UPDATE jobassignments SET dimensionvalues = '[]' WHERE dimensionvalues = '' OR dimensionvalues IS NULL;");
            migrationBuilder.Sql("UPDATE payslips SET dimensionvalues = '[]' WHERE dimensionvalues = '' OR dimensionvalues IS NULL;");
            migrationBuilder.Sql("UPDATE payslips SET allocation = '[]' WHERE allocation = '' OR allocation IS NULL;");


        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
