using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BistaiPaperTrading.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPnlAndAccountOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "owner_id",
                table: "trading_accounts",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "realized_pnl",
                table: "positions",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "realized_pnl",
                table: "ledger_transactions",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.UpdateData(
                table: "trading_accounts",
                keyColumn: "id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000001"),
                column: "owner_id",
                value: "SYSTEM");

            migrationBuilder.CreateIndex(
                name: "IX_trading_accounts_owner_id",
                table: "trading_accounts",
                column: "owner_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_trading_accounts_owner_id",
                table: "trading_accounts");

            migrationBuilder.DropColumn(
                name: "owner_id",
                table: "trading_accounts");

            migrationBuilder.DropColumn(
                name: "realized_pnl",
                table: "positions");

            migrationBuilder.DropColumn(
                name: "realized_pnl",
                table: "ledger_transactions");
        }
    }
}
