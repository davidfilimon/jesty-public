using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AllowDuplicatePlaylistSongs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_playlist_songs",
                table: "playlist_songs");

            migrationBuilder.AddColumn<Guid>(
                name: "id",
                table: "playlist_songs",
                type: "uuid",
                nullable: false,
                defaultValueSql: "gen_random_uuid()");

            migrationBuilder.AddPrimaryKey(
                name: "PK_playlist_songs",
                table: "playlist_songs",
                column: "id");

            migrationBuilder.CreateIndex(
                name: "IX_playlist_songs_playlist_id_song_id",
                table: "playlist_songs",
                columns: new[] { "playlist_id", "song_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_playlist_songs",
                table: "playlist_songs");

            migrationBuilder.DropIndex(
                name: "IX_playlist_songs_playlist_id_song_id",
                table: "playlist_songs");

            migrationBuilder.DropColumn(
                name: "id",
                table: "playlist_songs");

            migrationBuilder.AddPrimaryKey(
                name: "PK_playlist_songs",
                table: "playlist_songs",
                columns: new[] { "playlist_id", "song_id" });
        }
    }
}
