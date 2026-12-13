using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddServerSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "sync_key",
                table: "server_settings",
                type: "character varying(100)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "server_peers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", nullable: false),
                    base_url = table.Column<string>(type: "character varying(500)", nullable: false),
                    sync_key = table.Column<string>(type: "character varying(100)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_sync_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_sync_error = table.Column<string>(type: "character varying(1000)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_server_peers", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "peer_songs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    peer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    remote_song_id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_song_id = table.Column<Guid>(type: "uuid", nullable: true),
                    title = table.Column<string>(type: "character varying(300)", nullable: false),
                    artist = table.Column<string>(type: "character varying(300)", nullable: true),
                    album = table.Column<string>(type: "character varying(300)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_peer_songs", x => x.id);
                    table.ForeignKey(
                        name: "FK_peer_songs_server_peers_peer_id",
                        column: x => x.peer_id,
                        principalTable: "server_peers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "shared_playlists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    peer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    remote_playlist_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", nullable: false),
                    remote_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shared_playlists", x => x.id);
                    table.ForeignKey(
                        name: "FK_shared_playlists_server_peers_peer_id",
                        column: x => x.peer_id,
                        principalTable: "server_peers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "shared_playlist_imports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    shared_playlist_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_playlist_id = table.Column<Guid>(type: "uuid", nullable: false),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shared_playlist_imports", x => x.id);
                    table.ForeignKey(
                        name: "FK_shared_playlist_imports_shared_playlists_shared_playlist_id",
                        column: x => x.shared_playlist_id,
                        principalTable: "shared_playlists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_shared_playlist_imports_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "shared_playlist_songs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    shared_playlist_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    peer_song_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shared_playlist_songs", x => x.id);
                    table.ForeignKey(
                        name: "FK_shared_playlist_songs_peer_songs_peer_song_id",
                        column: x => x.peer_song_id,
                        principalTable: "peer_songs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_shared_playlist_songs_shared_playlists_shared_playlist_id",
                        column: x => x.shared_playlist_id,
                        principalTable: "shared_playlists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_peer_songs_local_song_id",
                table: "peer_songs",
                column: "local_song_id");

            migrationBuilder.CreateIndex(
                name: "IX_peer_songs_peer_id_remote_song_id",
                table: "peer_songs",
                columns: new[] { "peer_id", "remote_song_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_server_peers_base_url",
                table: "server_peers",
                column: "base_url",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_shared_playlist_imports_shared_playlist_id_user_id",
                table: "shared_playlist_imports",
                columns: new[] { "shared_playlist_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_shared_playlist_imports_user_id",
                table: "shared_playlist_imports",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_shared_playlist_songs_peer_song_id",
                table: "shared_playlist_songs",
                column: "peer_song_id");

            migrationBuilder.CreateIndex(
                name: "IX_shared_playlist_songs_shared_playlist_id_position",
                table: "shared_playlist_songs",
                columns: new[] { "shared_playlist_id", "position" });

            migrationBuilder.CreateIndex(
                name: "IX_shared_playlists_peer_id_remote_playlist_id",
                table: "shared_playlists",
                columns: new[] { "peer_id", "remote_playlist_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "shared_playlist_imports");

            migrationBuilder.DropTable(
                name: "shared_playlist_songs");

            migrationBuilder.DropTable(
                name: "peer_songs");

            migrationBuilder.DropTable(
                name: "shared_playlists");

            migrationBuilder.DropTable(
                name: "server_peers");

            migrationBuilder.DropColumn(
                name: "sync_key",
                table: "server_settings");
        }
    }
}
