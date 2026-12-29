using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Jesty.Music.Api.Domain;

namespace Jesty.Music.Api.Infrastructure;

public sealed class MusicDbContext(DbContextOptions<MusicDbContext> options)
    : DbContext(options)
{
    /// <summary>
    /// Folds accented characters to their base letters. In PostgreSQL this is
    /// translated to the <c>unaccent</c> function so server-side search matches
    /// the accent-insensitive index clients build in memory. The body below is
    /// the fallback for providers that evaluate it in C# (the in-memory tests).
    /// </summary>
    public static string Unaccent(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Folds accents and case and drops punctuation without splitting words, so
    /// "wouldn't" matches "wouldnt" and "Hello, World!" matches "hello world".
    /// PostgreSQL maps this to <c>jesty_search_normalize</c>; the body below is
    /// the fallback for providers that evaluate it in C# (the in-memory tests).
    /// </summary>
    public static string SearchNormalize(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        var pendingSpace = false;
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                if (pendingSpace && builder.Length > 0)
                {
                    builder.Append(' ');
                }

                pendingSpace = false;
                builder.Append(char.ToLowerInvariant(character));
            }
            else if (char.IsWhiteSpace(character))
            {
                pendingSpace = true;
            }
        }

        return builder.ToString();
    }

    public DbSet<Song> Songs => Set<Song>();
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<UserRadioVoice> UserRadioVoices => Set<UserRadioVoice>();
    public DbSet<DirectMessage> DirectMessages => Set<DirectMessage>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<InviteCode> InviteCodes => Set<InviteCode>();
    public DbSet<ServerSettings> ServerSettings => Set<ServerSettings>();
    public DbSet<Playlist> Playlists => Set<Playlist>();
    public DbSet<PlaylistSong> PlaylistSongs => Set<PlaylistSong>();
    public DbSet<PlaylistMember> PlaylistMembers => Set<PlaylistMember>();
    public DbSet<LikedSong> LikedSongs => Set<LikedSong>();
    public DbSet<SongRating> SongRatings => Set<SongRating>();
    public DbSet<CollectionCover> CollectionCovers => Set<CollectionCover>();
    public DbSet<PlayEvent> PlayEvents => Set<PlayEvent>();
    public DbSet<RecommendationFeedback> RecommendationFeedback => Set<RecommendationFeedback>();
    public DbSet<BlockedArtist> BlockedArtists => Set<BlockedArtist>();
    public DbSet<UserSmartPlaylist> UserSmartPlaylists => Set<UserSmartPlaylist>();
    public DbSet<SongFeatures> SongFeatures => Set<SongFeatures>();
    public DbSet<SongCover> SongCovers => Set<SongCover>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<ReleaseNotificationState> ReleaseNotificationStates => Set<ReleaseNotificationState>();
    public DbSet<ServerPeer> ServerPeers => Set<ServerPeer>();
    public DbSet<PeerSong> PeerSongs => Set<PeerSong>();
    public DbSet<SharedPlaylist> SharedPlaylists => Set<SharedPlaylist>();
    public DbSet<SharedPlaylistSong> SharedPlaylistSongs => Set<SharedPlaylistSong>();
    public DbSet<SharedPlaylistImport> SharedPlaylistImports => Set<SharedPlaylistImport>();
    public DbSet<SharedPlaylistDismissal> SharedPlaylistDismissals => Set<SharedPlaylistDismissal>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("unaccent");
        modelBuilder.HasDbFunction(
                typeof(MusicDbContext).GetMethod(nameof(Unaccent), [typeof(string)])!)
            .HasName("unaccent")
            .HasSchema("public");
        modelBuilder.HasDbFunction(
                typeof(MusicDbContext).GetMethod(nameof(SearchNormalize), [typeof(string)])!)
            .HasName("jesty_search_normalize")
            .HasSchema("public");

        modelBuilder.Entity<Song>(entity =>
        {
            entity.ToTable("songs");
            entity.HasKey(song => song.Id);
            entity.Property(song => song.Id).HasColumnName("id");
            entity.Property(song => song.Title)
                .HasColumnName("title")
                .HasColumnType("character varying(300)")
                .IsRequired();
            entity.Property(song => song.Artist)
                .HasColumnName("artist")
                .HasColumnType("character varying(300)");
            entity.Property(song => song.Album)
                .HasColumnName("album")
                .HasColumnType("character varying(300)");
            entity.Property(song => song.AlbumFromTags)
                .HasColumnName("album_from_tags")
                .HasDefaultValue(true);
            entity.Property(song => song.Genre)
                .HasColumnName("genre")
                .HasColumnType("character varying(100)");
            entity.Property(song => song.GenreFromTags)
                .HasColumnName("genre_from_tags")
                .HasDefaultValue(true);
            entity.Property(song => song.Year).HasColumnName("year");
            entity.Property(song => song.Country)
                .HasColumnName("country")
                .HasColumnType("character varying(16)");
            entity.HasIndex(song => song.Genre);
            entity.HasIndex(song => song.Year);
            entity.HasIndex(song => song.Country);
            // The library endpoint orders by artist then title, and server-side
            // listings keep the same order so the database can scan the index.
            entity.HasIndex(song => new { song.Artist, song.Title });
            entity.Property(song => song.FilePath)
                .HasColumnName("file_path")
                .HasColumnType("text")
                .IsRequired();
            entity.HasIndex(song => song.FilePath).IsUnique();
            entity.Property(song => song.Format)
                .HasColumnName("format")
                .HasColumnType("character varying(20)")
                .IsRequired();
            entity.Property(song => song.DurationSeconds)
                .HasColumnName("duration_seconds")
                .HasColumnType("integer");
            entity.Property(song => song.SizeBytes).HasColumnName("size_bytes").IsRequired();
            entity.Property(song => song.ModifiedAt).HasColumnName("modified_at").IsRequired();
            entity.Property(song => song.IndexedAt).HasColumnName("indexed_at").IsRequired();
            entity.Property(song => song.MetadataEdited)
                .HasColumnName("metadata_edited")
                .HasDefaultValue(false);
            entity.Property(song => song.MetadataUpdatedAt)
                .HasColumnName("metadata_updated_at");
            entity.Property(song => song.MetadataLookupAt)
                .HasColumnName("metadata_lookup_at");
            entity.Property(song => song.ExternalPopularity)
                .HasColumnName("external_popularity");
            entity.Property(song => song.PopularityLookupAt)
                .HasColumnName("popularity_lookup_at");
            entity.Property(song => song.CoverSourceUrl)
                .HasColumnName("cover_source_url")
                .HasColumnType("character varying(500)");
        });
        modelBuilder.Entity<UserAccount>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(user => user.Id);
            entity.Property(user => user.Id).HasColumnName("id");
            entity.Property(user => user.Username)
                .HasColumnName("username")
                .HasColumnType("character varying(64)")
                .IsRequired();
            entity.HasIndex(user => user.Username).IsUnique();
            entity.Property(user => user.Email)
                .HasColumnName("email")
                .HasColumnType("character varying(254)");
            entity.HasIndex(user => user.Email)
                .IsUnique()
                .HasFilter("\"email\" IS NOT NULL");
            entity.Property(user => user.PasswordHash)
                .HasColumnName("password_hash")
                .HasColumnType("text")
                .IsRequired();
            entity.Property(user => user.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(user => user.Role)
                .HasColumnName("role")
                .HasColumnType("character varying(16)")
                .HasDefaultValue(UserRoles.User)
                .IsRequired();
            entity.Property(user => user.FailedLoginCount)
                .HasColumnName("failed_login_count")
                .HasDefaultValue(0);
            entity.Property(user => user.LockoutEnd).HasColumnName("lockout_end");
            entity.Property(user => user.LastSeenAt).HasColumnName("last_seen_at");
            entity.Property(user => user.CurrentSongId).HasColumnName("current_song_id");
            entity.Property(user => user.AvatarContentType)
                .HasColumnName("avatar_content_type")
                .HasColumnType("character varying(64)");
            entity.Property(user => user.AvatarData).HasColumnName("avatar_data");
            entity.Property(user => user.ListenBrainzToken)
                .HasColumnName("listenbrainz_token")
                .HasColumnType("character varying(200)");
            entity.Property(user => user.TasteGenresJson).HasColumnName("taste_genres_json");
            entity.Property(user => user.TasteOriginsJson).HasColumnName("taste_origins_json");
            entity.Property(user => user.TasteArtistsJson).HasColumnName("taste_artists_json");
            entity.Property(user => user.TasteConfigured)
                .HasColumnName("taste_configured")
                .HasDefaultValue(false);
        });
        modelBuilder.Entity<UserRadioVoice>(entity =>
        {
            entity.ToTable("user_radio_voices");
            entity.HasKey(voice => voice.UserId);
            entity.Property(voice => voice.UserId).HasColumnName("user_id");
            entity.Property(voice => voice.RefText)
                .HasColumnName("ref_text")
                .HasColumnType("text")
                .IsRequired();
            entity.Property(voice => voice.AudioData)
                .HasColumnName("audio_data")
                .IsRequired();
            entity.Property(voice => voice.DurationSeconds)
                .HasColumnName("duration_seconds");
            entity.Property(voice => voice.UseCustom)
                .HasColumnName("use_custom")
                .HasDefaultValue(false);
            entity.Property(voice => voice.UpdatedAt)
                .HasColumnName("updated_at")
                .IsRequired();
            entity.HasOne<UserAccount>()
                .WithMany()
                .HasForeignKey(voice => voice.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.ToTable("refresh_tokens");
            entity.HasKey(token => token.Id);
            entity.Property(token => token.Id).HasColumnName("id");
            entity.Property(token => token.UserId).HasColumnName("user_id");
            entity.Property(token => token.TokenHash)
                .HasColumnName("token_hash")
                .HasColumnType("character(64)")
                .IsRequired();
            entity.HasIndex(token => token.TokenHash).IsUnique();
            entity.Property(token => token.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(token => token.ExpiresAt).HasColumnName("expires_at").IsRequired();
            entity.Property(token => token.RevokedAt).HasColumnName("revoked_at");
            entity.Property(token => token.ReplacedById).HasColumnName("replaced_by_id");
            entity.Property(token => token.SessionId).HasColumnName("session_id").IsRequired();
            entity.HasIndex(token => token.SessionId);
            entity.Property(token => token.ClientId)
                .HasColumnName("client_id")
                .HasColumnType("character varying(100)");
            entity.Property(token => token.DeviceName)
                .HasColumnName("device_name")
                .HasColumnType("character varying(200)");
            entity.Property(token => token.LastSeenAt).HasColumnName("last_seen_at");
            entity.Property(token => token.GraceUsedAt).HasColumnName("grace_used_at");
            entity.HasOne(token => token.User)
                .WithMany(user => user.RefreshTokens)
                .HasForeignKey(token => token.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<InviteCode>(entity =>
        {
            entity.ToTable("invite_codes");
            entity.HasKey(invite => invite.Id);
            entity.Property(invite => invite.Id).HasColumnName("id");
            entity.Property(invite => invite.Code)
                .HasColumnName("code")
                .HasColumnType("character varying(32)")
                .IsRequired();
            entity.HasIndex(invite => invite.Code).IsUnique();
            entity.Property(invite => invite.Note)
                .HasColumnName("note")
                .HasColumnType("character varying(200)");
            entity.Property(invite => invite.CreatedByUserId).HasColumnName("created_by_user_id");
            entity.Property(invite => invite.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(invite => invite.ExpiresAt).HasColumnName("expires_at");
            entity.Property(invite => invite.MaxUses).HasColumnName("max_uses");
            entity.Property(invite => invite.UseCount)
                .HasColumnName("use_count")
                .HasDefaultValue(0);
            entity.Property(invite => invite.LastUsedAt).HasColumnName("last_used_at");
            entity.Property(invite => invite.LastUsedByUserId).HasColumnName("last_used_by_user_id");
        });
        modelBuilder.Entity<ServerSettings>(entity =>
        {
            entity.ToTable("server_settings");
            entity.HasKey(settings => settings.Id);
            entity.Property(settings => settings.Id).HasColumnName("id");
            entity.Property(settings => settings.RequireInvite)
                .HasColumnName("require_invite")
                .HasDefaultValue(false);
            entity.Property(settings => settings.SyncKey)
                .HasColumnName("sync_key")
                .HasColumnType("character varying(100)");
        });
        modelBuilder.Entity<Playlist>(entity =>
        {
            entity.ToTable("playlists");
            entity.HasKey(playlist => playlist.Id);
            entity.Property(playlist => playlist.Id).HasColumnName("id");
            entity.Property(playlist => playlist.UserId).HasColumnName("user_id");
            entity.Property(playlist => playlist.Name)
                .HasColumnName("name")
                .HasColumnType("character varying(100)")
                .IsRequired();
            entity.Property(playlist => playlist.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(playlist => playlist.UpdatedAt).HasColumnName("updated_at").IsRequired();
            entity.Property(playlist => playlist.CoverContentType)
                .HasColumnName("cover_content_type")
                .HasColumnType("character varying(64)");
            entity.Property(playlist => playlist.CoverData).HasColumnName("cover_data");
            entity.Property(playlist => playlist.IsPublic)
                .HasColumnName("is_public")
                .HasDefaultValue(true);
            entity.HasIndex(playlist => new { playlist.UserId, playlist.CreatedAt });
            entity.HasOne(playlist => playlist.User)
                .WithMany(user => user.Playlists)
                .HasForeignKey(playlist => playlist.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PlaylistSong>(entity =>
        {
            entity.ToTable("playlist_songs");
            entity.HasKey(track => track.Id);
            entity.Property(track => track.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("gen_random_uuid()");
            entity.Property(track => track.PlaylistId).HasColumnName("playlist_id");
            entity.Property(track => track.SongId).HasColumnName("song_id");
            entity.Property(track => track.Position).HasColumnName("position").IsRequired();
            entity.Property(track => track.AddedAt).HasColumnName("added_at").IsRequired();
            entity.HasIndex(track => new { track.PlaylistId, track.Position });
            entity.HasIndex(track => new { track.PlaylistId, track.SongId });
            entity.HasOne(track => track.Playlist)
                .WithMany(playlist => playlist.Songs)
                .HasForeignKey(track => track.PlaylistId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(track => track.Song)
                .WithMany(song => song.Playlists)
                .HasForeignKey(track => track.SongId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PlaylistMember>(entity =>
        {
            entity.ToTable("playlist_members");
            entity.HasKey(member => new { member.PlaylistId, member.UserId });
            entity.Property(member => member.PlaylistId).HasColumnName("playlist_id");
            entity.Property(member => member.UserId).HasColumnName("user_id");
            entity.Property(member => member.AddedAt).HasColumnName("added_at").IsRequired();
            entity.HasIndex(member => member.UserId);
            entity.HasOne(member => member.Playlist)
                .WithMany(playlist => playlist.Members)
                .HasForeignKey(member => member.PlaylistId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(member => member.User)
                .WithMany()
                .HasForeignKey(member => member.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LikedSong>(entity =>
        {
            entity.ToTable("liked_songs");
            entity.HasKey(like => new { like.UserId, like.SongId });
            entity.Property(like => like.UserId).HasColumnName("user_id");
            entity.Property(like => like.SongId).HasColumnName("song_id");
            entity.Property(like => like.LikedAt).HasColumnName("liked_at").IsRequired();
            entity.HasIndex(like => new { like.UserId, like.LikedAt });
            entity.HasOne(like => like.User)
                .WithMany(user => user.LikedSongs)
                .HasForeignKey(like => like.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(like => like.Song)
                .WithMany(song => song.Likes)
                .HasForeignKey(like => like.SongId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SongRating>(entity =>
        {
            entity.ToTable("song_ratings");
            entity.HasKey(rating => new { rating.UserId, rating.SongId });
            entity.Property(rating => rating.UserId).HasColumnName("user_id");
            entity.Property(rating => rating.SongId).HasColumnName("song_id");
            entity.Property(rating => rating.Rating).HasColumnName("rating").IsRequired();
            entity.Property(rating => rating.RatedAt).HasColumnName("rated_at").IsRequired();
            entity.HasIndex(rating => new { rating.UserId, rating.RatedAt });
            entity.HasOne(rating => rating.User)
                .WithMany()
                .HasForeignKey(rating => rating.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(rating => rating.Song)
                .WithMany()
                .HasForeignKey(rating => rating.SongId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<CollectionCover>(entity =>
        {
            entity.ToTable("collection_covers");
            entity.HasKey(cover => cover.Id);
            entity.Property(cover => cover.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("gen_random_uuid()");
            entity.Property(cover => cover.Scope)
                .HasColumnName("scope")
                .HasColumnType("character varying(16)")
                .IsRequired();
            // The shared library cover has no owner; liked covers belong to one
            // user and are removed with that account.
            entity.Property(cover => cover.UserId).HasColumnName("user_id");
            entity.Property(cover => cover.ContentType)
                .HasColumnName("content_type")
                .HasColumnType("character varying(32)")
                .IsRequired();
            entity.Property(cover => cover.Data).HasColumnName("data").IsRequired();
            entity.Property(cover => cover.UpdatedAt).HasColumnName("updated_at").IsRequired();
            entity.HasIndex(cover => cover.Scope)
                .IsUnique()
                .HasFilter("\"user_id\" IS NULL");
            entity.HasIndex(cover => new { cover.Scope, cover.UserId })
                .IsUnique()
                .HasFilter("\"user_id\" IS NOT NULL");
            entity.HasOne(cover => cover.User)
                .WithMany()
                .HasForeignKey(cover => cover.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PlayEvent>(entity =>
        {
            entity.ToTable("play_events");
            entity.HasKey(play => play.Id);
            entity.Property(play => play.Id).HasColumnName("id");
            entity.Property(play => play.UserId).HasColumnName("user_id");
            entity.Property(play => play.SongId).HasColumnName("song_id");
            entity.Property(play => play.PlayedAt).HasColumnName("played_at").IsRequired();
            entity.Property(play => play.SessionId).HasColumnName("session_id");
            entity.Property(play => play.Source).HasColumnName("source").HasColumnType("character varying(32)");
            entity.Property(play => play.SourceId).HasColumnName("source_id");
            entity.Property(play => play.RecommendationReason)
                .HasColumnName("recommendation_reason")
                .HasColumnType("character varying(300)");
            entity.Property(play => play.RecommendationRank).HasColumnName("recommendation_rank");
            entity.Property(play => play.Device).HasColumnName("device").HasColumnType("character varying(32)");
            entity.Property(play => play.EndedAt).HasColumnName("ended_at");
            entity.Property(play => play.ListenedSeconds).HasColumnName("listened_seconds");
            entity.Property(play => play.DurationSeconds).HasColumnName("duration_seconds");
            entity.Property(play => play.Completed).HasColumnName("completed");
            entity.Property(play => play.Skipped).HasColumnName("skipped");
            entity.HasIndex(play => new { play.UserId, play.PlayedAt });
            entity.HasIndex(play => new { play.SongId, play.PlayedAt });
            entity.HasIndex(play => new { play.SessionId, play.PlayedAt });
            entity.HasOne(play => play.User)
                .WithMany()
                .HasForeignKey(play => play.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(play => play.Song)
                .WithMany()
                .HasForeignKey(play => play.SongId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RecommendationFeedback>(entity =>
        {
            entity.ToTable("recommendation_feedback");
            entity.HasKey(feedback => feedback.Id);
            entity.Property(feedback => feedback.Id).HasColumnName("id");
            entity.Property(feedback => feedback.UserId).HasColumnName("user_id");
            entity.Property(feedback => feedback.SongId).HasColumnName("song_id");
            entity.Property(feedback => feedback.Kind)
                .HasColumnName("kind")
                .HasColumnType("character varying(8)")
                .IsRequired();
            entity.Property(feedback => feedback.CreatedAt).HasColumnName("created_at").IsRequired();
            // One reaction per listener and track: changing your mind updates the row.
            entity.HasIndex(feedback => new { feedback.UserId, feedback.SongId }).IsUnique();
            entity.HasIndex(feedback => new { feedback.UserId, feedback.CreatedAt });
            entity.HasOne(feedback => feedback.User)
                .WithMany()
                .HasForeignKey(feedback => feedback.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(feedback => feedback.Song)
                .WithMany()
                .HasForeignKey(feedback => feedback.SongId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<BlockedArtist>(entity =>
        {
            entity.ToTable("blocked_artists");
            entity.HasKey(block => block.Id);
            entity.Property(block => block.Id).HasColumnName("id");
            entity.Property(block => block.UserId).HasColumnName("user_id");
            entity.Property(block => block.ArtistName)
                .HasColumnName("artist_name")
                .HasMaxLength(200)
                .IsRequired();
            entity.Property(block => block.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.HasIndex(block => new { block.UserId, block.ArtistName });
            entity.HasIndex(block => new { block.UserId, block.CreatedAt });
            entity.HasOne(block => block.User)
                .WithMany()
                .HasForeignKey(block => block.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SongFeatures>(entity =>
        {
            entity.ToTable("song_features");
            entity.HasKey(features => features.SongId);
            entity.Property(features => features.SongId).HasColumnName("song_id");
            entity.Property(features => features.Bpm).HasColumnName("bpm");
            entity.Property(features => features.Energy).HasColumnName("energy").IsRequired();
            entity.Property(features => features.Valence).HasColumnName("valence").IsRequired();
            entity.Property(features => features.Danceability).HasColumnName("danceability").IsRequired();
            entity.Property(features => features.Brightness).HasColumnName("brightness").IsRequired();
            entity.Property(features => features.Acousticness).HasColumnName("acousticness").IsRequired();
            entity.Property(features => features.MfccMean)
                .HasColumnName("mfcc_mean")
                .HasColumnType("double precision[]");
            entity.Property(features => features.MfccStd)
                .HasColumnName("mfcc_std")
                .HasColumnType("double precision[]");
            entity.Property(features => features.IntegratedLoudness).HasColumnName("integrated_loudness");
            entity.Property(features => features.Peak).HasColumnName("peak");
            entity.Property(features => features.AnalyzedAt).HasColumnName("analyzed_at").IsRequired();
            entity.Property(features => features.AnalyzerVersion)
                .HasColumnName("analyzer_version")
                .HasColumnType("character varying(32)")
                .IsRequired();
            entity.HasOne(features => features.Song)
                .WithOne()
                .HasForeignKey<SongFeatures>(features => features.SongId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SongCover>(entity =>
        {
            entity.ToTable("song_covers");
            entity.HasKey(cover => cover.SongId);
            entity.Property(cover => cover.SongId).HasColumnName("song_id");
            entity.Property(cover => cover.ContentType)
                .HasColumnName("content_type")
                .HasColumnType("character varying(32)")
                .IsRequired();
            entity.Property(cover => cover.Data).HasColumnName("data").IsRequired();
            entity.Property(cover => cover.UpdatedAt).HasColumnName("updated_at").IsRequired();
            entity.HasOne(cover => cover.Song)
                .WithOne()
                .HasForeignKey<SongCover>(cover => cover.SongId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PushDevice>(entity =>
        {
            entity.ToTable("push_devices");
            entity.HasKey(device => device.Id);
            entity.Property(device => device.Id).HasColumnName("id");
            entity.Property(device => device.UserId).HasColumnName("user_id");
            entity.Property(device => device.Token)
                .HasColumnName("token")
                .HasColumnType("character varying(200)")
                .IsRequired();
            // One row per phone, whichever account registered it last.
            entity.HasIndex(device => device.Token).IsUnique();
            entity.HasIndex(device => device.UserId);
            entity.Property(device => device.Platform)
                .HasColumnName("platform")
                .HasColumnType("character varying(16)")
                .IsRequired();
            entity.Property(device => device.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(device => device.UpdatedAt).HasColumnName("updated_at").IsRequired();
            entity.HasOne(device => device.User)
                .WithMany()
                .HasForeignKey(device => device.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ReleaseNotificationState>(entity =>
        {
            entity.ToTable("release_notification_states");
            entity.HasKey(state => state.UserId);
            entity.Property(state => state.UserId).HasColumnName("user_id");
            entity.Property(state => state.LastNotifiedReleaseDate)
                .HasColumnName("last_notified_release_date")
                .HasColumnType("date");
            entity.Property(state => state.LastSeenReleaseDate)
                .HasColumnName("last_seen_release_date")
                .HasColumnType("date");
            entity.Property(state => state.UpdatedAt).HasColumnName("updated_at").IsRequired();
            entity.HasOne(state => state.User)
                .WithMany()
                .HasForeignKey(state => state.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ServerPeer>(entity =>
        {
            entity.ToTable("server_peers");
            entity.HasKey(peer => peer.Id);
            entity.Property(peer => peer.Id).HasColumnName("id");
            entity.Property(peer => peer.Name)
                .HasColumnName("name")
                .HasColumnType("character varying(100)")
                .IsRequired();
            entity.Property(peer => peer.BaseUrl)
                .HasColumnName("base_url")
                .HasColumnType("character varying(500)")
                .IsRequired();
            entity.HasIndex(peer => peer.BaseUrl).IsUnique();
            entity.Property(peer => peer.SyncKey)
                .HasColumnName("sync_key")
                .HasColumnType("character varying(100)")
                .IsRequired();
            entity.Property(peer => peer.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(peer => peer.LastSyncAt).HasColumnName("last_sync_at");
            entity.Property(peer => peer.LastSyncError)
                .HasColumnName("last_sync_error")
                .HasColumnType("character varying(1000)");
        });
        modelBuilder.Entity<PeerSong>(entity =>
        {
            entity.ToTable("peer_songs");
            entity.HasKey(song => song.Id);
            entity.Property(song => song.Id).HasColumnName("id");
            entity.Property(song => song.PeerId).HasColumnName("peer_id");
            entity.Property(song => song.RemoteSongId).HasColumnName("remote_song_id");
            entity.Property(song => song.LocalSongId).HasColumnName("local_song_id");
            entity.Property(song => song.Title)
                .HasColumnName("title")
                .HasColumnType("character varying(300)")
                .IsRequired();
            entity.Property(song => song.Artist)
                .HasColumnName("artist")
                .HasColumnType("character varying(300)");
            entity.Property(song => song.Album)
                .HasColumnName("album")
                .HasColumnType("character varying(300)");
            entity.HasIndex(song => new { song.PeerId, song.RemoteSongId }).IsUnique();
            entity.HasIndex(song => song.LocalSongId);
            entity.HasOne(song => song.Peer)
                .WithMany(peer => peer.Songs)
                .HasForeignKey(song => song.PeerId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SharedPlaylist>(entity =>
        {
            entity.ToTable("shared_playlists");
            entity.HasKey(playlist => playlist.Id);
            entity.Property(playlist => playlist.Id).HasColumnName("id");
            entity.Property(playlist => playlist.PeerId).HasColumnName("peer_id");
            entity.Property(playlist => playlist.RemotePlaylistId).HasColumnName("remote_playlist_id");
            entity.Property(playlist => playlist.Name)
                .HasColumnName("name")
                .HasColumnType("character varying(100)")
                .IsRequired();
            entity.Property(playlist => playlist.RemoteUpdatedAt)
                .HasColumnName("remote_updated_at")
                .IsRequired();
            entity.Property(playlist => playlist.SyncedAt).HasColumnName("synced_at").IsRequired();
            entity.Property(playlist => playlist.CoverContentType).HasColumnName("cover_content_type");
            entity.Property(playlist => playlist.CoverData).HasColumnName("cover_data");
            entity.HasIndex(playlist => new { playlist.PeerId, playlist.RemotePlaylistId }).IsUnique();
            entity.HasOne(playlist => playlist.Peer)
                .WithMany(peer => peer.Playlists)
                .HasForeignKey(playlist => playlist.PeerId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SharedPlaylistSong>(entity =>
        {
            entity.ToTable("shared_playlist_songs");
            entity.HasKey(track => track.Id);
            entity.Property(track => track.Id).HasColumnName("id");
            entity.Property(track => track.SharedPlaylistId).HasColumnName("shared_playlist_id");
            entity.Property(track => track.Position).HasColumnName("position").IsRequired();
            entity.Property(track => track.PeerSongId).HasColumnName("peer_song_id");
            entity.HasIndex(track => new { track.SharedPlaylistId, track.Position });
            entity.HasOne(track => track.Playlist)
                .WithMany(playlist => playlist.Songs)
                .HasForeignKey(track => track.SharedPlaylistId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(track => track.PeerSong)
                .WithMany()
                .HasForeignKey(track => track.PeerSongId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SharedPlaylistImport>(entity =>
        {
            entity.ToTable("shared_playlist_imports");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.SharedPlaylistId).HasColumnName("shared_playlist_id");
            entity.Property(item => item.UserId).HasColumnName("user_id");
            entity.Property(item => item.LocalPlaylistId).HasColumnName("local_playlist_id");
            entity.Property(item => item.ImportedAt).HasColumnName("imported_at").IsRequired();
            entity.HasIndex(item => new { item.SharedPlaylistId, item.UserId }).IsUnique();
            entity.HasOne(item => item.Playlist)
                .WithMany()
                .HasForeignKey(item => item.SharedPlaylistId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserAccount>()
                .WithMany()
                .HasForeignKey(item => item.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SharedPlaylistDismissal>(entity =>
        {
            entity.ToTable("shared_playlist_dismissals");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.SharedPlaylistId).HasColumnName("shared_playlist_id");
            entity.Property(item => item.UserId).HasColumnName("user_id");
            entity.Property(item => item.DismissedAt).HasColumnName("dismissed_at").IsRequired();
            entity.HasIndex(item => new { item.SharedPlaylistId, item.UserId }).IsUnique();
            entity.HasOne(item => item.Playlist)
                .WithMany()
                .HasForeignKey(item => item.SharedPlaylistId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserAccount>()
                .WithMany()
                .HasForeignKey(item => item.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<UserSmartPlaylist>(entity =>
        {
            entity.ToTable("user_smart_playlists");
            entity.HasKey(playlist => playlist.Id);
            entity.Property(playlist => playlist.Id).HasColumnName("id");
            entity.Property(playlist => playlist.UserId).HasColumnName("user_id");
            entity.Property(playlist => playlist.Name)
                .HasColumnName("name")
                .HasColumnType("character varying(100)")
                .IsRequired();
            entity.Property(playlist => playlist.RulesJson)
                .HasColumnName("rules_json")
                .HasColumnType("text")
                .IsRequired();
            entity.Property(playlist => playlist.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(playlist => playlist.UpdatedAt).HasColumnName("updated_at").IsRequired();
            entity.HasIndex(playlist => new { playlist.UserId, playlist.CreatedAt });
            entity.HasOne(playlist => playlist.User)
                .WithMany()
                .HasForeignKey(playlist => playlist.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<DirectMessage>(entity =>
        {
            entity.ToTable("direct_messages");
            entity.HasKey(message => message.Id);
            entity.Property(message => message.Id).HasColumnName("id");
            entity.Property(message => message.SenderId).HasColumnName("sender_id");
            entity.Property(message => message.RecipientId).HasColumnName("recipient_id");
            entity.Property(message => message.Kind).HasColumnName("kind").HasMaxLength(16).IsRequired();
            entity.Property(message => message.SongId).HasColumnName("song_id");
            entity.Property(message => message.ArtistName).HasColumnName("artist_name").HasMaxLength(200);
            entity.Property(message => message.AlbumName).HasColumnName("album_name").HasMaxLength(300);
            entity.Property(message => message.AlbumArtist).HasColumnName("album_artist").HasMaxLength(200);
            entity.Property(message => message.AlbumCoverUrl).HasColumnName("album_cover_url").HasMaxLength(500);
            entity.Property(message => message.AlbumUrl).HasColumnName("album_url").HasMaxLength(500);
            entity.Property(message => message.PlaylistId).HasColumnName("playlist_id");
            entity.Property(message => message.PlaylistName).HasColumnName("playlist_name").HasMaxLength(100);
            entity.Property(message => message.PlaylistSongCount).HasColumnName("playlist_song_count");
            entity.Property(message => message.Text).HasColumnName("text").HasMaxLength(1000);
            entity.Property(message => message.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(message => message.ReadAt).HasColumnName("read_at");
            entity.HasIndex(message => new { message.SenderId, message.RecipientId, message.CreatedAt });
            entity.HasIndex(message => new { message.RecipientId, message.ReadAt });
            entity.HasOne<UserAccount>()
                .WithMany()
                .HasForeignKey(message => message.SenderId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserAccount>()
                .WithMany()
                .HasForeignKey(message => message.RecipientId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Song>()
                .WithMany()
                .HasForeignKey(message => message.SongId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<Playlist>()
                .WithMany()
                .HasForeignKey(message => message.PlaylistId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
