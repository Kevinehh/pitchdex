using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pitchdex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScaleBackgroundWork : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "invitations_checked_at",
                table: "connected_accounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_messages_account_id_sent_at",
                table: "messages",
                columns: new[] { "account_id", "sent_at" },
                filter: "kind = 'LinkedInInvitation' AND direction = 'Outbound' AND accepted_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_messages_account_id_sent_at",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "invitations_checked_at",
                table: "connected_accounts");
        }
    }
}
