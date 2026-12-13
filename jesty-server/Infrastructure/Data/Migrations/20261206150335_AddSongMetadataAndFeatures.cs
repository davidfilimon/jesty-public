using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSongMetadataAndFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "genre",
                table: "songs",
                type: "character varying(100)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "year",
                table: "songs",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "song_features",
                columns: table => new
                {
                    song_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bpm = table.Column<double>(type: "double precision", nullable: true),
                    energy = table.Column<double>(type: "double precision", nullable: false),
                    valence = table.Column<double>(type: "double precision", nullable: false),
                    danceability = table.Column<double>(type: "double precision", nullable: false),
                    brightness = table.Column<double>(type: "double precision", nullable: false),
                    acousticness = table.Column<double>(type: "double precision", nullable: false),
                    analyzed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    analyzer_version = table.Column<string>(type: "character varying(32)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_song_features", x => x.song_id);
                    table.ForeignKey(
                        name: "FK_song_features_songs_song_id",
                        column: x => x.song_id,
                        principalTable: "songs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_songs_genre",
                table: "songs",
                column: "genre");

            migrationBuilder.CreateIndex(
                name: "IX_songs_year",
                table: "songs",
                column: "year");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "song_features");

            migrationBuilder.DropIndex(
                name: "IX_songs_genre",
                table: "songs");

            migrationBuilder.DropIndex(
                name: "IX_songs_year",
                table: "songs");

            migrationBuilder.DropColumn(
                name: "genre",
                table: "songs");

            migrationBuilder.DropColumn(
                name: "year",
                table: "songs");
        }
    }
}
