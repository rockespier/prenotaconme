using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrenotaConMe.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWhatsApp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "whatsapp_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    phone_number_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    waba_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    display_phone_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    verified_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    protected_token = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_whatsapp_accounts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "whatsapp_inbound_messages",
                columns: table => new
                {
                    message_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_whatsapp_inbound_messages", x => x.message_id);
                });

            migrationBuilder.CreateTable(
                name: "whatsapp_link_tokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_whatsapp_link_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_whatsapp_link_tokens_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "whatsapp_links",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    wa_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    last_inbound_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_whatsapp_links", x => x.id);
                    table.ForeignKey(
                        name: "fk_whatsapp_links_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_accounts_phone_number_id",
                table: "whatsapp_accounts",
                column: "phone_number_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_accounts_tenant_unique",
                table: "whatsapp_accounts",
                column: "tenant_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_inbound_messages_received_at",
                table: "whatsapp_inbound_messages",
                column: "received_at");

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_link_tokens_code",
                table: "whatsapp_link_tokens",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_link_tokens_tenant_id",
                table: "whatsapp_link_tokens",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_link_tokens_user_id",
                table: "whatsapp_link_tokens",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_links_tenant_id",
                table: "whatsapp_links",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_links_tenant_id_user_id",
                table: "whatsapp_links",
                columns: new[] { "tenant_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_links_tenant_id_wa_id",
                table: "whatsapp_links",
                columns: new[] { "tenant_id", "wa_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_whatsapp_links_user_id",
                table: "whatsapp_links",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "whatsapp_accounts");

            migrationBuilder.DropTable(
                name: "whatsapp_inbound_messages");

            migrationBuilder.DropTable(
                name: "whatsapp_link_tokens");

            migrationBuilder.DropTable(
                name: "whatsapp_links");
        }
    }
}
