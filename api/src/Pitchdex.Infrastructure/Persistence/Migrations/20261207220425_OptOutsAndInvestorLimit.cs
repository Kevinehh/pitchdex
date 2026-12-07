using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pitchdex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OptOutsAndInvestorLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "postal_address",
                table: "workspaces",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "do_not_contacts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    linkedin_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_do_not_contacts", x => x.id);
                    table.ForeignKey(
                        name: "fk_do_not_contacts_workspaces_source_workspace_id",
                        column: x => x.source_workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "investor_contacts",
                columns: table => new
                {
                    investor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    first_contacted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_contacted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_investor_contacts", x => new { x.investor_id, x.workspace_id });
                    table.ForeignKey(
                        name: "fk_investor_contacts_investors_investor_id",
                        column: x => x.investor_id,
                        principalTable: "investors",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_investor_contacts_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "signing_keys",
                columns: table => new
                {
                    name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    protected_value = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_signing_keys", x => x.name);
                });

            migrationBuilder.CreateIndex(
                name: "ix_do_not_contacts_email",
                table: "do_not_contacts",
                column: "email",
                unique: true,
                filter: "email IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_do_not_contacts_linkedin_id",
                table: "do_not_contacts",
                column: "linkedin_id",
                unique: true,
                filter: "linkedin_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_do_not_contacts_source_workspace_id",
                table: "do_not_contacts",
                column: "source_workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_investor_contacts_investor_id_last_contacted_at",
                table: "investor_contacts",
                columns: new[] { "investor_id", "last_contacted_at" });

            migrationBuilder.CreateIndex(
                name: "ix_investor_contacts_workspace_id",
                table: "investor_contacts",
                column: "workspace_id");

            // Workspaces already writing to shared investors count from the start, so they carry
            // on past the weekly limit and newcomers are counted against them.
            migrationBuilder.Sql(
                """
                INSERT INTO investor_contacts (investor_id, workspace_id, first_contacted_at, last_contacted_at)
                SELECT l.investor_id, m.workspace_id, min(m.sent_at), max(m.sent_at)
                FROM messages m
                JOIN leads l ON l.id = m.lead_id
                WHERE m.direction = 'Outbound' AND l.investor_id IS NOT NULL
                GROUP BY l.investor_id, m.workspace_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "do_not_contacts");

            migrationBuilder.DropTable(
                name: "investor_contacts");

            migrationBuilder.DropTable(
                name: "signing_keys");

            migrationBuilder.DropColumn(
                name: "postal_address",
                table: "workspaces");
        }
    }
}
