using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSmartPlaylistsAndTasteProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "taste_artists_json",
                table: "users",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "taste_configured",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "taste_genres_json",
                table: "users",
                type: "text",
                nullable: true);

            // Existing accounts keep seeing the whole library; only accounts
            // created after this migration start the taste onboarding.
            migrationBuilder.Sql("UPDATE users SET taste_configured = TRUE;");

            migrationBuilder.AddColumn<string>(
                name: "taste_origins_json",
                table: "users",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "user_smart_playlists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", nullable: false),
                    rules_json = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_smart_playlists", x => x.id);
                    table.ForeignKey(
                        name: "FK_user_smart_playlists_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_user_smart_playlists_user_id_created_at",
                table: "user_smart_playlists",
                columns: new[] { "user_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_smart_playlists");

            migrationBuilder.DropColumn(
                name: "taste_artists_json",
                table: "users");

            migrationBuilder.DropColumn(
                name: "taste_configured",
                table: "users");

            migrationBuilder.DropColumn(
                name: "taste_genres_json",
                table: "users");

            migrationBuilder.DropColumn(
                name: "taste_origins_json",
                table: "users");
        }
    }
}
