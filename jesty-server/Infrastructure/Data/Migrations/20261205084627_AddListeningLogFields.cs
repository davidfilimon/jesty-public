using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddListeningLogFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_play_events_song_id",
                table: "play_events");

            migrationBuilder.AddColumn<bool>(
                name: "completed",
                table: "play_events",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device",
                table: "play_events",
                type: "character varying(32)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "duration_seconds",
                table: "play_events",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ended_at",
                table: "play_events",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "listened_seconds",
                table: "play_events",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "recommendation_rank",
                table: "play_events",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "recommendation_reason",
                table: "play_events",
                type: "character varying(300)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "session_id",
                table: "play_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "skipped",
                table: "play_events",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source",
                table: "play_events",
                type: "character varying(32)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_id",
                table: "play_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_play_events_session_id_played_at",
                table: "play_events",
                columns: new[] { "session_id", "played_at" });

            migrationBuilder.CreateIndex(
                name: "IX_play_events_song_id_played_at",
                table: "play_events",
                columns: new[] { "song_id", "played_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_play_events_session_id_played_at",
                table: "play_events");

            migrationBuilder.DropIndex(
                name: "IX_play_events_song_id_played_at",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "completed",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "device",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "duration_seconds",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "ended_at",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "listened_seconds",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "recommendation_rank",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "recommendation_reason",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "session_id",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "skipped",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "source",
                table: "play_events");

            migrationBuilder.DropColumn(
                name: "source_id",
                table: "play_events");

            migrationBuilder.CreateIndex(
                name: "IX_play_events_song_id",
                table: "play_events",
                column: "song_id");
        }
    }
}
