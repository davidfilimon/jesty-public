using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBlockedArtists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "blocked_artists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    artist_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_blocked_artists", x => x.id);
                    table.ForeignKey(
                        name: "FK_blocked_artists_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_blocked_artists_user_id_artist_name",
                table: "blocked_artists",
                columns: new[] { "user_id", "artist_name" });

            migrationBuilder.CreateIndex(
                name: "IX_blocked_artists_user_id_created_at",
                table: "blocked_artists",
                columns: new[] { "user_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "blocked_artists");
        }
    }
}
