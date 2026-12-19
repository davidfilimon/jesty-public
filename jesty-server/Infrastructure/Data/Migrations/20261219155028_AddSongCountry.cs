using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSongCountry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "country",
                table: "songs",
                type: "character varying(16)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_songs_country",
                table: "songs",
                column: "country");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_songs_country",
                table: "songs");

            migrationBuilder.DropColumn(
                name: "country",
                table: "songs");
        }
    }
}
