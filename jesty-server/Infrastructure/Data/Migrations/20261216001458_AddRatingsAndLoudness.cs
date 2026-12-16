using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRatingsAndLoudness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "integrated_loudness",
                table: "song_features",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "peak",
                table: "song_features",
                type: "double precision",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "song_ratings",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    song_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rating = table.Column<int>(type: "integer", nullable: false),
                    rated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_song_ratings", x => new { x.user_id, x.song_id });
                    table.ForeignKey(
                        name: "FK_song_ratings_songs_song_id",
                        column: x => x.song_id,
                        principalTable: "songs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_song_ratings_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_song_ratings_song_id",
                table: "song_ratings",
                column: "song_id");

            migrationBuilder.CreateIndex(
                name: "IX_song_ratings_user_id_rated_at",
                table: "song_ratings",
                columns: new[] { "user_id", "rated_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "song_ratings");

            migrationBuilder.DropColumn(
                name: "integrated_loudness",
                table: "song_features");

            migrationBuilder.DropColumn(
                name: "peak",
                table: "song_features");
        }
    }
}
