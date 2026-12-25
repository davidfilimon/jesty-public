using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddUserRadioVoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_radio_voices",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ref_text = table.Column<string>(type: "text", nullable: false),
                    audio_data = table.Column<byte[]>(type: "bytea", nullable: false),
                    duration_seconds = table.Column<double>(type: "double precision", nullable: false),
                    use_custom = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_radio_voices", x => x.user_id);
                    table.ForeignKey(
                        name: "FK_user_radio_voices_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_radio_voices");
        }
    }
}
