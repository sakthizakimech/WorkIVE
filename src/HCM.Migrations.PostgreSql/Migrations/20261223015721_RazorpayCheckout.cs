using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class RazorpayCheckout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "pendinginvoiceid",
                table: "subscriptions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "pendingprorated",
                table: "subscriptions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "paymentorderid",
                table: "invoices",
                type: "citext",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "pendinginvoiceid",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "pendingprorated",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "paymentorderid",
                table: "invoices");
        }
    }
}
