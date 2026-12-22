using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RepairJsonDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Rows that existed when these JSON columns were added got an empty string, which cannot be read as a list.
            migrationBuilder.Sql("UPDATE [JobAssignments] SET [DimensionValues] = '[]' WHERE [DimensionValues] = '' OR [DimensionValues] IS NULL;");
            migrationBuilder.Sql("UPDATE [Payslips] SET [DimensionValues] = '[]' WHERE [DimensionValues] = '' OR [DimensionValues] IS NULL;");
            migrationBuilder.Sql("UPDATE [Payslips] SET [Allocation] = '[]' WHERE [Allocation] = '' OR [Allocation] IS NULL;");


        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
