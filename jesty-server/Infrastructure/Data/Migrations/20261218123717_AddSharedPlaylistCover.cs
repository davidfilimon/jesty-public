using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSharedPlaylistCover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "cover_content_type",
                table: "shared_playlists",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "cover_data",
                table: "shared_playlists",
                type: "bytea",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cover_content_type",
                table: "shared_playlists");

            migrationBuilder.DropColumn(
                name: "cover_data",
                table: "shared_playlists");
        }
    }
}
