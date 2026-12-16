using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSessionMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "client_id",
                table: "refresh_tokens",
                type: "character varying(100)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_name",
                table: "refresh_tokens",
                type: "character varying(200)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_seen_at",
                table: "refresh_tokens",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "session_id",
                table: "refresh_tokens",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_session_id",
                table: "refresh_tokens",
                column: "session_id");

            // Tokens created before sessions existed keep their own id as the
            // session so they appear as separate devices instead of one bucket.
            migrationBuilder.Sql(
                "UPDATE refresh_tokens SET session_id = id "
                + "WHERE session_id = '00000000-0000-0000-0000-000000000000';");
            migrationBuilder.Sql(
                "UPDATE refresh_tokens SET last_seen_at = created_at "
                + "WHERE last_seen_at IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_refresh_tokens_session_id",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "device_name",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "last_seen_at",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "session_id",
                table: "refresh_tokens");
        }
    }
}
