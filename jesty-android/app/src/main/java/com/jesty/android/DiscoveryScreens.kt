package com.jesty.android

import android.content.Intent
import android.net.Uri
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.AddCircleOutline
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Person
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Shuffle
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import coil.compose.AsyncImage
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.util.Locale
import java.util.concurrent.atomic.AtomicLong

private val commaBandNames = setOf(
    "tyler, the creator",
    "earth, wind & fire",
    "crosby, stills & nash",
    "crosby, stills, nash & young",
    "emerson, lake & palmer",
    "blood, sweat & tears",
    "peter, paul and mary",
)

fun primaryArtistName(raw: String?): String {
    if (raw.isNullOrBlank()) return "Unknown artist"
    val original = raw.trim()
    val feat = Regex("(?i)\\s+(feat\\.?|ft\\.?|featuring|with)\\s+.*$").find(original)
    val lead = (if (feat != null) original.substring(0, feat.range.first) else original).trim()
    if (lead.isEmpty()) return original
    // A connector (&, +, "and") without commas keeps one band name whole
    // ("Simon & Garfunkel"). With commas it is a co-credit list and the lead
    // act is the first name, even when a later act contains a connector
    // ("The Weeknd, Travis Scott, Florence + The Machine" -> "The Weeknd").
    val normalized = lead.replace(Regex("\\s+"), " ").trim().lowercase()
    if (normalized in commaBandNames) return lead
    val segments = lead.split(Regex("\\s*[,;]\\s*")).map { it.trim() }.filter { it.isNotEmpty() }
    return segments.firstOrNull() ?: lead
}

fun songsForArtist(songs: List<Song>, artist: String): List<Song> {
    val target = artist.trim()
    if (target.isEmpty()) return emptyList()
    return songs
        .filter { song ->
            val raw = song.artist ?: return@filter false
            raw.equals(target, ignoreCase = true) ||
                primaryArtistName(raw).equals(target, ignoreCase = true)
        }
        .sortedWith(
            compareByDescending<Song> { it.externalPopularity ?: -1 }
                .thenBy { it.album?.lowercase().orEmpty() }
                .thenBy { it.filePath.lowercase() }
        )
}

fun albumRecommendationFor(song: Song, songs: List<Song>): AlbumRecommendation? {
    albumFromLibrary(song, songs)?.let { return it }
    val album = song.album?.trim()?.takeIf { it.isNotEmpty() } ?: return null
    return AlbumRecommendation(
        album = album,
        artist = song.artist,
        coverSongId = song.id,
        reason = "",
        songs = listOf(song),
    )
}

fun albumFromLibrary(song: Song, songs: List<Song>): AlbumRecommendation? {
    val album = song.album?.trim()?.takeIf { it.isNotEmpty() } ?: return null
    val tracks = songs
        .filter { candidate ->
            candidate.album?.trim()?.equals(album, ignoreCase = true) == true
        }
        .sortedBy { it.filePath.lowercase() }
    val cover = tracks.firstOrNull() ?: return null
    val artists = tracks
        .mapNotNull { it.artist?.trim()?.takeIf { raw -> raw.isNotEmpty() } }
        .map { primaryArtistName(it) }
        .distinct()
    val artist = when {
        artists.isEmpty() -> song.artist
        artists.size == 1 -> artists.first()
        else -> "Various artists"
    }
    return AlbumRecommendation(
        album = album,
        artist = artist,
        coverSongId = cover.id,
        reason = "",
        songs = tracks,
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun PublicProfileDialog(
    viewModel: JestyViewModel,
    userId: String,
    username: String = "",
    role: String = "",
    hasAvatar: Boolean = false,
    isOnline: Boolean = false,
    onDismiss: () -> Unit,
) {
    var profile by remember(userId) { mutableStateOf<PublicUserProfile?>(null) }
    var loading by remember(userId) { mutableStateOf(true) }
    var error by remember(userId) { mutableStateOf<String?>(null) }
    var notice by remember(userId) { mutableStateOf<String?>(null) }
    var copyError by remember(userId) { mutableStateOf<String?>(null) }
    var artistTarget by remember { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()

    LaunchedEffect(userId) {
        loading = true
        try {
            profile = viewModel.fetchPublicProfile(userId)
            error = null
        } catch (failure: Exception) {
            error = failure.message ?: "Could not load this profile."
        } finally {
            loading = false
        }
    }

    val shownName = profile?.username?.takeIf { it.isNotBlank() } ?: username.ifBlank { "Profile" }
    val shownRole = profile?.role?.takeIf { it.isNotBlank() } ?: role
    val shownAvatar = profile?.hasAvatar ?: hasAvatar
    // Match the iOS sheet: the activity state comes from the row that opened
    // the profile, so a listener with no current song stays "Idle".

    JestySheet(onDismiss = onDismiss, heightFraction = 0.92f) {
        Column(Modifier.fillMaxSize()) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(start = 20.dp, end = 20.dp, top = 16.dp, bottom = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(Modifier.weight(1f)) {
                    Text("Profile", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 17.sp)
                    if (username.isNotBlank() || profile?.username != null) {
                        Text(shownName, color = JestyColors.Muted, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                }
                CircleIconButton(Icons.Default.Close, "Close", onClick = onDismiss)
            }
            Column(
                modifier = Modifier
                    .fillMaxSize()
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 20.dp)
                    .padding(top = 8.dp, bottom = 24.dp),
                verticalArrangement = Arrangement.spacedBy(22.dp),
            ) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    UserAvatar(
                        viewModel = viewModel,
                        userId = userId,
                        hasAvatar = shownAvatar,
                        size = 68.dp,
                        isOnline = isOnline,
                        contentDescription = shownName,
                    )
                    Spacer(Modifier.width(14.dp))
                    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(
                            shownName,
                            color = JestyColors.Text,
                            fontWeight = FontWeight.Bold,
                            fontSize = 20.sp,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Box(
                                modifier = Modifier
                                    .size(7.dp)
                                    .clip(CircleShape)
                                    .background(if (isOnline) JestyColors.Accent else JestyColors.Muted),
                            )
                            Spacer(Modifier.width(6.dp))
                            Text(
                                if (isOnline) "Listening now" else "Idle",
                                color = JestyColors.Secondary,
                                fontSize = 12.sp,
                            )
                        }
                        if (shownRole.isNotBlank()) {
                            Text(
                                shownRole.replaceFirstChar { it.uppercase() },
                                color = JestyColors.Muted,
                                fontSize = 11.sp,
                                fontWeight = FontWeight.SemiBold,
                            )
                        }
                    }
                    Spacer(Modifier.weight(1f))
                }
                if (loading && profile == null) {
                    Box(Modifier.fillMaxWidth().padding(top = 24.dp), contentAlignment = Alignment.Center) {
                        CircularProgressIndicator(color = JestyColors.Accent)
                    }
                } else if (profile == null) {
                    error?.let { message ->
                        Text(
                            message,
                            color = JestyColors.Accent,
                            fontSize = 12.sp,
                            modifier = Modifier.fillMaxWidth().padding(top = 24.dp),
                        )
                    }
                } else {
                    profile?.let { data ->
                        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            ProfileStat(data.playCount.toString(), "Plays", Modifier.weight(1f))
                            ProfileStat(data.likedSongCount.toString(), "Liked", Modifier.weight(1f))
                            ProfileStat(data.playlistCount.toString(), "Playlists", Modifier.weight(1f))
                        }
                        notice?.let { message ->
                            Text(message, color = JestyColors.Success, fontSize = 12.sp)
                        }
                        copyError?.let { message ->
                            Text(message, color = JestyColors.Accent, fontSize = 12.sp)
                        }
                        data.currentSong?.let { song ->
                            ProfileSection("Listening now") {
                                ProfileSongRow(viewModel, song)
                            }
                        }
                        if (data.playlists.isNotEmpty()) {
                            ProfileSection("Playlists") {
                                Column {
                                    data.playlists.forEach { playlist ->
                                        val canCopy = playlist.isOwner != true && userId != viewModel.tokens?.userId
                                        Row(
                                            modifier = Modifier.fillMaxWidth().padding(vertical = 7.dp),
                                            verticalAlignment = Alignment.CenterVertically,
                                        ) {
                                            Text(
                                                playlist.name,
                                                color = JestyColors.Text,
                                                fontSize = 14.sp,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                                modifier = Modifier.weight(1f),
                                            )
                                            Spacer(Modifier.width(10.dp))
                                            Text(
                                                playlist.songCount.toString(),
                                                color = JestyColors.Muted,
                                                fontSize = 12.sp,
                                                style = TextStyle(fontFeatureSettings = "tnum"),
                                            )
                                            if (canCopy) {
                                                Spacer(Modifier.width(10.dp))
                                                IconButton(
                                                    onClick = {
                                                        scope.launch {
                                                            copyError = null
                                                            notice = null
                                                            try {
                                                                val copy = viewModel.copyPublicPlaylist(userId, playlist.id)
                                                                notice = "Added ${copy.name}."
                                                                viewModel.refreshLibrary()
                                                            } catch (failure: Exception) {
                                                                copyError = failure.message ?: "Could not copy that playlist."
                                                            }
                                                        }
                                                    },
                                                    modifier = Modifier.size(28.dp),
                                                ) {
                                                    Icon(
                                                        Icons.Default.AddCircleOutline,
                                                        contentDescription = "Save to my library",
                                                        tint = JestyColors.Accent,
                                                        modifier = Modifier.size(18.dp),
                                                    )
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        if (data.recentPlays.isNotEmpty()) {
                            ProfileSection("Recently played") {
                                Column {
                                    data.recentPlays.take(10).forEach { play ->
                                        Row(
                                            modifier = Modifier.fillMaxWidth().padding(vertical = 5.dp),
                                            verticalAlignment = Alignment.CenterVertically,
                                        ) {
                                            Artwork(play.song, viewModel, 36.dp)
                                            Spacer(Modifier.width(10.dp))
                                            Column(
                                                modifier = Modifier.weight(1f),
                                                verticalArrangement = Arrangement.spacedBy(1.dp),
                                            ) {
                                                Text(
                                                    play.song.title,
                                                    color = JestyColors.Text,
                                                    fontWeight = FontWeight.SemiBold,
                                                    fontSize = 12.sp,
                                                    maxLines = 1,
                                                    overflow = TextOverflow.Ellipsis,
                                                )
                                                Text(
                                                    play.song.artist ?: "Unknown artist",
                                                    color = JestyColors.Secondary,
                                                    fontSize = 11.sp,
                                                    maxLines = 1,
                                                    overflow = TextOverflow.Ellipsis,
                                                )
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        if (data.favoriteArtists.isNotEmpty()) {
                            ProfileSection("Top artists") {
                                FlowRow(
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    verticalArrangement = Arrangement.spacedBy(8.dp),
                                ) {
                                    data.favoriteArtists.forEach { artist ->
                                        val name = primaryArtistName(artist.name)
                                        Text(
                                            text = name,
                                            color = JestyColors.Secondary,
                                            fontSize = 12.sp,
                                            fontWeight = FontWeight.SemiBold,
                                            modifier = Modifier
                                                .clip(RoundedCornerShape(50))
                                                .background(JestyColors.SurfaceElevated)
                                                .clickable { artistTarget = name }
                                                .padding(horizontal = 10.dp, vertical = 5.dp),
                                        )
                                    }
                                }
                            }
                        }
                        error?.let { message ->
                            Text(message, color = JestyColors.Accent, fontSize = 12.sp)
                        }
                    }
                }
            }
        }
    }
    artistTarget?.let { name ->
        ArtistDialog(viewModel, name) { artistTarget = null }
    }
}

@Composable
private fun ProfileSection(title: String, content: @Composable () -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(title, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 17.sp)
        content()
    }
}

@Composable
private fun ProfileSongRow(viewModel: JestyViewModel, song: Song) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clickable { viewModel.player.play(song, listOf(song), 0) }
            .padding(vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Artwork(song, viewModel, 48.dp)
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Text(
                song.title,
                color = JestyColors.Text,
                fontWeight = FontWeight.SemiBold,
                fontSize = 14.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Text(
                song.artist ?: "Unknown artist",
                color = JestyColors.Secondary,
                fontSize = 12.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        song.durationSeconds?.let { seconds ->
            Spacer(Modifier.width(8.dp))
            Text(
                formatDuration(seconds.toDouble()),
                color = JestyColors.Muted,
                fontSize = 12.sp,
                style = TextStyle(fontFeatureSettings = "tnum"),
            )
        }
    }
}

@Composable
private fun ProfileStat(value: String, label: String, modifier: Modifier = Modifier) {
    Column(
        modifier = modifier.clip(RoundedCornerShape(12.dp)).background(JestyColors.Surface).padding(vertical = 12.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(2.dp),
    ) {
        Text(
            value,
            color = JestyColors.Text,
            fontWeight = FontWeight.Bold,
            fontSize = 16.sp,
            style = TextStyle(fontFeatureSettings = "tnum"),
            maxLines = 1,
        )
        Text(label, color = JestyColors.Muted, fontSize = 10.sp)
    }
}

private data class LocalArtistAlbum(val name: String, val cover: Song, val songs: List<Song>)

@Composable
fun ArtistDialog(viewModel: JestyViewModel, artistName: String, onDismiss: () -> Unit) {
    val artist = primaryArtistName(artistName)
    var profile by remember(artist) { mutableStateOf<ArtistProfile?>(null) }
    var loading by remember(artist) { mutableStateOf(true) }
    var error by remember(artist) { mutableStateOf<String?>(null) }
    var blocked by remember(artist) { mutableStateOf(false) }
    var blockBusy by remember(artist) { mutableStateOf(false) }
    var blockError by remember(artist) { mutableStateOf<String?>(null) }
    var songsExpanded by remember(artist) { mutableStateOf(false) }
    var showSend by remember(artist) { mutableStateOf(false) }
    var selectedAlbum by remember(artist) { mutableStateOf<AlbumRecommendation?>(null) }
    var pendingDelete by remember(artist) { mutableStateOf<Song?>(null) }
    val isAdmin = viewModel.tokens?.role == "admin"
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var remoteSongs by remember(artist) { mutableStateOf<List<Song>>(emptyList()) }
    LaunchedEffect(artist, viewModel.libraryPaged) {
        if (!viewModel.libraryPaged) {
            remoteSongs = emptyList()
            return@LaunchedEffect
        }
        remoteSongs = try {
            val collected = mutableListOf<Song>()
            var page = 1
            while (page <= 100) {
                val result = viewModel.fetchSongsPage(
                    artist = artist,
                    page = page,
                    pageSize = 200,
                    sort = "title",
                    direction = "asc",
                )
                collected += result.songs
                if (!result.hasMore) break
                page = result.page + 1
            }
            collected
        } catch (failure: CancellationException) {
            throw failure
        } catch (_: Exception) {
            emptyList()
        }
    }
    val sourceSongs = if (viewModel.libraryPaged) remoteSongs else viewModel.songs
    val artistSongs = remember(artist, sourceSongs) { songsForArtist(sourceSongs, artist) }
    val localAlbums = remember(artistSongs) {
        artistSongs.filter { !it.album.isNullOrBlank() }.groupBy { it.album ?: "" }.map { (album, songs) ->
            LocalArtistAlbum(album, songs.first(), songs)
        }
    }

    LaunchedEffect(artist) {
        loading = true
        error = null
        try {
            profile = viewModel.fetchArtist(artist)
        } catch (failure: Exception) {
            error = failure.message
            profile = null
        }
        blocked = try {
            viewModel.blockedArtists().any { it.equals(artist, ignoreCase = true) }
        } catch (_: Exception) {
            false
        }
        loading = false
    }

    JestySheet(onDismiss = onDismiss, heightFraction = 0.92f) {
            Column(Modifier.fillMaxSize()) {
                Row(Modifier.fillMaxWidth().padding(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.Close, "Close", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text(artist, color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        val albumCount = localAlbums.size
                        Text(
                            "$albumCount album${if (albumCount == 1) "" else "s"} in your library",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                        )
                    }
                }
                Column(
                    modifier = Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 24.dp),
                ) {
                    Column(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        Box(
                            modifier = Modifier.size(132.dp).clip(CircleShape).background(JestyColors.Surface),
                            contentAlignment = Alignment.Center,
                        ) {
                            if (!profile?.pictureUrl.isNullOrBlank()) {
                                AsyncImage(
                                    model = profile?.pictureUrl,
                                    contentDescription = artist,
                                    contentScale = ContentScale.Crop,
                                    modifier = Modifier.fillMaxSize(),
                                )
                            } else {
                                Icon(Icons.Default.Person, null, tint = JestyColors.Muted, modifier = Modifier.size(56.dp))
                            }
                        }
                        Spacer(Modifier.height(10.dp))
                        if (loading) {
                            Text("Looking up the artist…", color = JestyColors.Muted, fontSize = 12.sp)
                        }
                        error?.let {
                            Text(it, color = JestyColors.Muted, fontSize = 11.sp)
                        }
                        profile?.fans?.takeIf { it > 0 }?.let {
                            Text("${formatCompactCount(it.toLong())} fans on Deezer", color = JestyColors.Secondary, fontSize = 11.sp)
                        }
                        profile?.deezerUrl?.takeIf { isWebUrl(it) }?.let { url ->
                            Text(
                                "Open on Deezer",
                                color = JestyColors.Accent,
                                fontSize = 12.sp,
                                fontWeight = FontWeight.SemiBold,
                                modifier = Modifier
                                    .clickable {
                                        try {
                                            context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
                                        } catch (_: Exception) {
                                        }
                                    }
                                    .padding(4.dp),
                            )
                        }
                    }
                    Spacer(Modifier.height(12.dp))
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .horizontalScroll(rememberScrollState())
                            .padding(horizontal = 16.dp),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        if (artistSongs.isNotEmpty()) {
                            PillButton(
                                text = "Play",
                                onClick = { viewModel.player.play(artistSongs[0], artistSongs, 0) },
                                icon = Icons.Default.PlayArrow,
                            )
                            PillButton(
                                text = "Shuffle",
                                onClick = {
                                    val shuffled = artistSongs.shuffled()
                                    viewModel.player.play(shuffled[0], shuffled, 0)
                                },
                                icon = Icons.Default.Shuffle,
                                secondary = true,
                            )
                        }
                        PillButton(
                            text = "Send",
                            secondary = true,
                            onClick = { showSend = true },
                        )
                        PillButton(
                            text = "Share",
                            secondary = true,
                            onClick = { shareText(context, artist, artist) },
                        )
                        PillButton(
                            text = if (blocked) "Show in recommendations" else "Hide from recommendations",
                            secondary = true,
                            enabled = !blockBusy,
                            onClick = {
                                blockBusy = true
                                blockError = null
                                scope.launch {
                                    try {
                                        viewModel.setArtistBlocked(artist, !blocked)
                                        blocked = !blocked
                                        if (blocked) viewModel.loadHome()
                                    } catch (failure: Exception) {
                                        blockError = failure.message ?: "Could not update the block."
                                    } finally {
                                        blockBusy = false
                                    }
                                }
                            },
                        )
                    }
                    if (blocked) {
                        Text(
                            "This artist won’t appear in your recommendations.",
                            color = JestyColors.Muted,
                            fontSize = 11.sp,
                            modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
                        )
                    }
                    blockError?.let {
                        Text(it, color = JestyColors.Accent, fontSize = 11.sp, modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp))
                    }

                    if (localAlbums.isNotEmpty() || !profile?.albums.isNullOrEmpty()) {
                        SectionTitle("Albums")
                        LazyRow(
                            modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            items(localAlbums, key = { "local-${it.name}" }) { local ->
                                Column(
                                    modifier = Modifier.width(120.dp).clickable {
                                        selectedAlbum = AlbumRecommendation(
                                            album = local.name,
                                            artist = artist,
                                            coverSongId = local.cover.id,
                                            reason = "In your library",
                                            songs = local.songs,
                                        )
                                    },
                                ) {
                                    Artwork(local.cover, viewModel, 120.dp)
                                    Text(local.name, color = JestyColors.Text, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
                                    Text("${local.songs.size} songs", color = JestyColors.Secondary, fontSize = 10.sp)
                                }
                            }
                            val localNames = localAlbums.map { it.name.lowercase() }.toSet()
                            val remoteAlbums = profile?.albums.orEmpty()
                                .filterNot { it.title.lowercase() in localNames }
                                .distinctBy { "${it.title.lowercase()}|${it.recordType}" }
                            items(remoteAlbums, key = { "deezer-${it.title}-${it.recordType}" }) { album ->
                                Column(
                                    modifier = Modifier.width(120.dp).clickable {
                                        album.link?.takeIf { isWebUrl(it) }?.let { url ->
                                            try {
                                                context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
                                            } catch (_: Exception) {
                                            }
                                        }
                                    },
                                ) {
                                    Box(
                                        modifier = Modifier.size(120.dp).clip(RoundedCornerShape(12.dp)).background(JestyColors.SurfaceElevated),
                                        contentAlignment = Alignment.Center,
                                    ) {
                                        if (!album.coverUrl.isNullOrBlank()) {
                                            AsyncImage(
                                                model = album.coverUrl,
                                                contentDescription = album.title,
                                                contentScale = ContentScale.Crop,
                                                modifier = Modifier.fillMaxSize(),
                                            )
                                        } else {
                                            Text("♪", color = JestyColors.Muted, fontSize = 28.sp)
                                        }
                                    }
                                    Text(album.title, color = JestyColors.Text, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
                                    Text(
                                        listOfNotNull(album.recordType.takeIf { it.isNotBlank() }, album.releaseDate).joinToString(" · "),
                                        color = JestyColors.Secondary,
                                        fontSize = 10.sp,
                                    )
                                }
                            }
                        }
                    }

                    if (artistSongs.isNotEmpty()) {
                        SectionTitle("Songs")
                        val preview = if (songsExpanded) artistSongs else artistSongs.take(20)
                        preview.forEachIndexed { index, song ->
                            SongRow(
                                song = song,
                                viewModel = viewModel,
                                isCurrent = viewModel.player.currentSong?.id == song.id,
                                onPlay = { viewModel.player.play(song, artistSongs, index) },
                                onPlayNext = { viewModel.player.playNext(song) },
                                onAddToQueue = { viewModel.player.addToQueue(song) },
                                onDelete = if (isAdmin) { { pendingDelete = song } } else null,
                            )
                        }
                        if (!songsExpanded && artistSongs.size > 20) {
                            Box(Modifier.fillMaxWidth().padding(8.dp), contentAlignment = Alignment.Center) {
                                PillButton(
                                    text = "Show all ${artistSongs.size} songs",
                                    secondary = true,
                                    onClick = { songsExpanded = true },
                                )
                            }
                        }
                    }
                }
            }
        }
    selectedAlbum?.let { album ->
        AlbumDetailDialog(viewModel, album) { selectedAlbum = null }
    }
    if (showSend) {
        SendCardDialog(
            viewModel = viewModel,
            kind = "artist",
            title = artist,
            subtitle = "Artist",
            artist = artist,
        ) { showSend = false }
    }
    pendingDelete?.let { song ->
        AlertDialog(
            onDismissRequest = { pendingDelete = null },
            containerColor = JestyColors.Surface,
            title = { Text("Delete ${song.title}?", color = JestyColors.Text) },
            text = {
                Text(
                    "This removes the file from the server library.",
                    color = JestyColors.Secondary,
                    fontSize = 13.sp,
                )
            },
            confirmButton = {
                TextButton(onClick = {
                    pendingDelete = null
                    viewModel.deleteSong(song.id) {
                        remoteSongs = remoteSongs.filterNot { it.id == song.id }
                    }
                }) {
                    Text("Delete", color = JestyColors.Accent)
                }
            },
            dismissButton = {
                TextButton(onClick = { pendingDelete = null }) {
                    Text("Cancel", color = JestyColors.Secondary)
                }
            },
        )
    }
}

@Composable
fun AlbumDetailDialog(viewModel: JestyViewModel, album: AlbumRecommendation, onDismiss: () -> Unit) {
    val context = LocalContext.current
    var showArtist by remember(album.album, album.artist) { mutableStateOf(false) }
    var showSend by remember(album.album, album.artist) { mutableStateOf(false) }
    var songs by remember(album) { mutableStateOf(album.songs) }
    var pendingDelete by remember(album) { mutableStateOf<Song?>(null) }
    val isAdmin = viewModel.tokens?.role == "admin"
    LaunchedEffect(album.album, album.artist, viewModel.libraryPaged, album.fromMix) {
        if (!viewModel.libraryPaged || album.fromMix) return@LaunchedEffect
        val fetched = try {
            viewModel.fetchAlbumSongs(album.album, album.artist)
        } catch (failure: CancellationException) {
            throw failure
        } catch (_: Exception) {
            null
        }
        if (!fetched.isNullOrEmpty()) {
            songs = fetched
        }
    }
    JestySheet(onDismiss = onDismiss, heightFraction = 0.92f) {
            Column(Modifier.fillMaxSize()) {
                Row(Modifier.fillMaxWidth().padding(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.Close, "Close", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text(album.album.ifBlank { "Album" }, color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        val artist = album.artist
                        if (!artist.isNullOrBlank()) {
                            Text(
                                artist,
                                color = JestyColors.Accent,
                                fontSize = 12.sp,
                                modifier = Modifier.clickable { showArtist = true },
                            )
                        }
                    }
                }
                LazyColumn(Modifier.fillMaxSize()) {
                    item {
                        Column(
                            modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                        ) {
                            val coverSong = songs.firstOrNull { it.id == album.coverSongId } ?: songs.firstOrNull()
                            if (coverSong != null) {
                                Artwork(coverSong, viewModel, 150.dp)
                            } else {
                                Box(
                                    modifier = Modifier.size(150.dp).clip(RoundedCornerShape(16.dp)).background(JestyColors.SurfaceElevated),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    Text("♪", color = JestyColors.Muted, fontSize = 42.sp)
                                }
                            }
                            Spacer(Modifier.height(8.dp))
                            Text("${songs.size} song${if (songs.size == 1) "" else "s"}", color = JestyColors.Secondary, fontSize = 12.sp)
                            if (album.reason.isNotBlank()) {
                                Text(album.reason, color = JestyColors.Muted, fontSize = 11.sp)
                            }
                            Spacer(Modifier.height(8.dp))
                            Row(
                                modifier = Modifier.horizontalScroll(rememberScrollState()),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                if (songs.isNotEmpty()) {
                                    PillButton(
                                        text = "Play",
                                        icon = Icons.Default.PlayArrow,
                                        onClick = { viewModel.player.play(songs[0], songs, 0) },
                                    )
                                    PillButton(
                                        text = "Shuffle",
                                        icon = Icons.Default.Shuffle,
                                        secondary = true,
                                        onClick = {
                                            val shuffled = songs.shuffled()
                                            viewModel.player.play(shuffled[0], shuffled, 0)
                                        },
                                    )
                                }
                                PillButton(
                                    text = "Send",
                                    secondary = true,
                                    onClick = { showSend = true },
                                )
                                PillButton(
                                    text = "Share",
                                    secondary = true,
                                    onClick = {
                                        val text = listOfNotNull(album.album.ifBlank { null }, album.artist).joinToString(" — ")
                                        shareText(context, album.album.ifBlank { "Album" }, text)
                                    },
                                )
                            }
                            Spacer(Modifier.height(10.dp))
                        }
                    }
                    itemsIndexed(songs, key = { index, song -> "$index-${song.id}" }) { index, song ->
                        SongRow(
                            song = song,
                            viewModel = viewModel,
                            isCurrent = viewModel.player.currentSong?.id == song.id,
                            onPlay = { viewModel.player.play(song, songs, index) },
                            onPlayNext = { viewModel.player.playNext(song) },
                            onAddToQueue = { viewModel.player.addToQueue(song) },
                            onDelete = if (isAdmin) { { pendingDelete = song } } else null,
                        )
                    }
                }
            }
        }
    if (showArtist) {
        album.artist?.takeIf { it.isNotBlank() }?.let { artist ->
            ArtistDialog(viewModel, artist) { showArtist = false }
        }
    }
    if (showSend) {
        SendCardDialog(
            viewModel = viewModel,
            kind = "album",
            title = album.album.ifBlank { "Album" },
            subtitle = album.artist ?: "Album",
            album = album.album.ifBlank { "Album" },
            albumArtist = album.artist,
        ) { showSend = false }
    }
    pendingDelete?.let { song ->
        AlertDialog(
            onDismissRequest = { pendingDelete = null },
            containerColor = JestyColors.Surface,
            title = { Text("Delete ${song.title}?", color = JestyColors.Text) },
            text = {
                Text(
                    "This removes the file from the server library.",
                    color = JestyColors.Secondary,
                    fontSize = 13.sp,
                )
            },
            confirmButton = {
                TextButton(onClick = {
                    pendingDelete = null
                    viewModel.deleteSong(song.id) {
                        val remaining = songs.filterNot { it.id == song.id }
                        songs = remaining
                        if (remaining.isEmpty()) onDismiss()
                    }
                }) {
                    Text("Delete", color = JestyColors.Accent)
                }
            },
            dismissButton = {
                TextButton(onClick = { pendingDelete = null }) {
                    Text("Cancel", color = JestyColors.Secondary)
                }
            },
        )
    }
}

@Composable
fun SimilarSongsDialog(viewModel: JestyViewModel, seed: Song, onDismiss: () -> Unit) {
    var results by remember(seed.id) { mutableStateOf<List<Recommendation>>(emptyList()) }
    var loading by remember(seed.id) { mutableStateOf(true) }
    var error by remember(seed.id) { mutableStateOf<String?>(null) }
    LaunchedEffect(seed.id) {
        loading = true
        try {
            results = viewModel.fetchSimilarSongs(seed.id)
            error = null
        } catch (failure: Exception) {
            error = failure.message ?: "Could not find similar songs."
        } finally {
            loading = false
        }
    }
    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Surface(Modifier.fillMaxSize(), color = JestyColors.Background) {
            Column(Modifier.fillMaxSize()) {
                Row(Modifier.fillMaxWidth().padding(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.Close, "Close", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text("More like this", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                        Text(seed.title, color = JestyColors.Secondary, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                }
                ErrorNote(error)
                if (loading) {
                    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                        androidx.compose.material3.CircularProgressIndicator(color = JestyColors.Accent)
                    }
                } else if (results.isEmpty()) {
                    Text(
                        "No similar songs yet. Play and analyse a few more tracks first.",
                        color = JestyColors.Secondary,
                        fontSize = 13.sp,
                        modifier = Modifier.padding(16.dp),
                    )
                } else {
                    val queue = results.map { it.song }
                    LazyColumn(Modifier.fillMaxSize()) {
                        itemsIndexed(results, key = { index, item -> "$index-${item.song.id}" }) { index, item ->
                            SongRow(
                                song = item.song,
                                viewModel = viewModel,
                                isCurrent = viewModel.player.currentSong?.id == item.song.id,
                                onPlay = { viewModel.player.play(item.song, queue, index) },
                                onPlayNext = { viewModel.player.playNext(item.song) },
                                onAddToQueue = { viewModel.player.addToQueue(item.song) },
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
fun HomeFiltersDialog(
    filters: HomeFilters,
    genres: List<String>,
    origins: List<String>,
    originLabels: Map<String, String> = emptyMap(),
    onApply: (HomeFilters) -> Unit,
    onDismiss: () -> Unit,
) {
    var preset by remember(filters) { mutableStateOf(filters.preset) }
    var familiarity by remember(filters) { mutableStateOf(filters.familiarity.toFloat()) }
    var hideRecent by remember(filters) { mutableStateOf(filters.hideRecent) }
    var likedArtistsOnly by remember(filters) { mutableStateOf(filters.likedArtistsOnly) }
    var genre by remember(filters) { mutableStateOf(filters.genre.orEmpty()) }
    var origin by remember(filters) { mutableStateOf(filters.origin.orEmpty()) }
    var yearFrom by remember(filters) { mutableStateOf(filters.yearFrom?.toString().orEmpty()) }
    var yearTo by remember(filters) { mutableStateOf(filters.yearTo?.toString().orEmpty()) }
    var moodEnabled by remember(filters) { mutableStateOf(filters.energy != null || filters.valence != null) }
    var energy by remember(filters) { mutableStateOf(filters.energy?.toFloat() ?: 0.5f) }
    var valence by remember(filters) { mutableStateOf(filters.valence?.toFloat() ?: 0.5f) }

    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Surface(Modifier.fillMaxSize(), color = JestyColors.Background) {
            Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.Close, "Close", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text("Home filters", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                        Text("Shape the mix the recommender builds for you.", color = JestyColors.Secondary, fontSize = 12.sp)
                    }
                }
                SectionTitle("Preset")
                Row(
                    modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 16.dp),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    HomePreset.entries.forEach { option ->
                        PillButton(
                            text = option.label,
                            secondary = preset != option,
                            onClick = { preset = option },
                        )
                    }
                }
                SectionTitle("Familiarity")
                Text(
                    text = when {
                        familiarity < 0.34f -> "More familiar"
                        familiarity > 0.66f -> "More new"
                        else -> "Balanced"
                    },
                    color = JestyColors.Text,
                    fontSize = 13.sp,
                    modifier = Modifier.padding(horizontal = 16.dp),
                )
                Slider(
                    value = familiarity,
                    onValueChange = { familiarity = it },
                    valueRange = 0f..1f,
                    modifier = Modifier.padding(horizontal = 16.dp),
                    colors = SliderDefaults.colors(
                        thumbColor = JestyColors.Text,
                        activeTrackColor = JestyColors.Accent,
                        inactiveTrackColor = JestyColors.Line,
                    ),
                )
                Row(
                    modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(Modifier.weight(1f)) {
                        Text("Hide recently played", color = JestyColors.Text, fontSize = 14.sp)
                        Text("Keep the shelf fresh.", color = JestyColors.Secondary, fontSize = 11.sp)
                    }
                    Switch(
                        checked = hideRecent,
                        onCheckedChange = { hideRecent = it },
                        colors = SwitchDefaults.colors(checkedThumbColor = Color.White, checkedTrackColor = JestyColors.Accent),
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(Modifier.weight(1f)) {
                        Text("Liked artists only", color = JestyColors.Text, fontSize = 14.sp)
                        Text("Only artists you liked before.", color = JestyColors.Secondary, fontSize = 11.sp)
                    }
                    Switch(
                        checked = likedArtistsOnly,
                        onCheckedChange = { likedArtistsOnly = it },
                        colors = SwitchDefaults.colors(checkedThumbColor = Color.White, checkedTrackColor = JestyColors.Accent),
                    )
                }
                SectionTitle("Genre")
                if (genres.isNotEmpty()) {
                    Row(
                        modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 16.dp),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        PillButton("Any", secondary = genre.isBlank(), onClick = { genre = "" })
                        genres.forEach { option ->
                            PillButton(
                                text = option,
                                secondary = !genre.equals(option, ignoreCase = true),
                                onClick = { genre = if (genre.equals(option, ignoreCase = true)) "" else option },
                            )
                        }
                    }
                } else {
                    OutlinedTextField(
                        value = genre,
                        onValueChange = { genre = it },
                        modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
                        label = { Text("Genre (optional)") },
                        singleLine = true,
                    )
                }
                if (origins.isNotEmpty()) {
                    SectionTitle("Origin")
                    Row(
                        modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 16.dp),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        PillButton("Any", secondary = origin.isBlank(), onClick = { origin = "" })
                        origins.forEach { option ->
                            val label = originLabels[option] ?: if (option.length == 2) {
                                option.uppercase()
                            } else {
                                option.replaceFirstChar { it.uppercase() }
                            }
                            PillButton(
                                text = label,
                                secondary = !origin.equals(option, ignoreCase = true),
                                onClick = { origin = if (origin.equals(option, ignoreCase = true)) "" else option },
                            )
                        }
                    }
                }
                SectionTitle("Era")
                Row(
                    modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    OutlinedTextField(
                        value = yearFrom,
                        onValueChange = { value -> yearFrom = value.filter { it.isDigit() }.take(4) },
                        modifier = Modifier.weight(1f),
                        label = { Text("From year") },
                        singleLine = true,
                    )
                    OutlinedTextField(
                        value = yearTo,
                        onValueChange = { value -> yearTo = value.filter { it.isDigit() }.take(4) },
                        modifier = Modifier.weight(1f),
                        label = { Text("To year") },
                        singleLine = true,
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(Modifier.weight(1f)) {
                        Text("Mood", color = JestyColors.Text, fontSize = 14.sp)
                        Text("Rank tracks with analysed energy and valence.", color = JestyColors.Secondary, fontSize = 11.sp)
                    }
                    Switch(
                        checked = moodEnabled,
                        onCheckedChange = { moodEnabled = it },
                        colors = SwitchDefaults.colors(checkedThumbColor = Color.White, checkedTrackColor = JestyColors.Accent),
                    )
                }
                if (moodEnabled) {
                    Text("Energy: ${String.format(Locale.US, "%.0f", energy * 100)}%", color = JestyColors.Text, fontSize = 12.sp, modifier = Modifier.padding(horizontal = 16.dp))
                    Slider(
                        value = energy,
                        onValueChange = { energy = it },
                        valueRange = 0f..1f,
                        modifier = Modifier.padding(horizontal = 16.dp),
                        colors = SliderDefaults.colors(thumbColor = JestyColors.Text, activeTrackColor = JestyColors.Accent, inactiveTrackColor = JestyColors.Line),
                    )
                    Text("Valence: ${String.format(Locale.US, "%.0f", valence * 100)}%", color = JestyColors.Text, fontSize = 12.sp, modifier = Modifier.padding(horizontal = 16.dp))
                    Slider(
                        value = valence,
                        onValueChange = { valence = it },
                        valueRange = 0f..1f,
                        modifier = Modifier.padding(horizontal = 16.dp),
                        colors = SliderDefaults.colors(thumbColor = JestyColors.Text, activeTrackColor = JestyColors.Accent, inactiveTrackColor = JestyColors.Line),
                    )
                }
                Spacer(Modifier.height(16.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    PillButton(
                        text = "Reset",
                        secondary = true,
                        onClick = {
                            onApply(HomeFilters())
                            onDismiss()
                        },
                    )
                    PillButton(
                        text = "Apply filters",
                        onClick = {
                            onApply(
                                HomeFilters(
                                    preset = preset,
                                    familiarity = familiarity.toDouble(),
                                    hideRecent = hideRecent,
                                    likedArtistsOnly = likedArtistsOnly,
                                    genre = genre.trim().takeIf { it.isNotEmpty() },
                                    origin = origin.trim().takeIf { it.isNotEmpty() },
                                    yearFrom = yearFrom.toIntOrNull(),
                                    yearTo = yearTo.toIntOrNull(),
                                    energy = if (moodEnabled) energy.toDouble() else null,
                                    valence = if (moodEnabled) valence.toDouble() else null,
                                )
                            )
                            onDismiss()
                        },
                    )
                }
            }
        }
    }
}

@Composable
fun AddSongsDialog(
    viewModel: JestyViewModel,
    playlistId: String,
    existingIds: Set<String>,
    onChanged: () -> Unit,
    onDismiss: () -> Unit,
) {
    var query by remember { mutableStateOf("") }
    var addedIds by remember { mutableStateOf<Set<String>>(emptySet()) }
    var busyId by remember { mutableStateOf<String?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()
    val searchQuery = remember(query) { prepareSearchQuery(query) }
    var pagedQuery by remember { mutableStateOf("") }
    var pagedSongs by remember { mutableStateOf<List<Song>>(emptyList()) }
    var pagedTotal by remember { mutableIntStateOf(0) }
    var pagedHasMore by remember { mutableStateOf(false) }
    var pagedPage by remember { mutableIntStateOf(1) }
    var pagedLoading by remember { mutableStateOf(false) }
    var pagedError by remember { mutableStateOf<String?>(null) }
    var pagedReloadNonce by remember { mutableIntStateOf(0) }
    val pagedSeq = remember { AtomicLong() }
    val pagedMode = viewModel.libraryPaged
    LaunchedEffect(query) {
        if (query.isNotBlank()) delay(250)
        pagedQuery = query
    }
    LaunchedEffect(pagedMode, pagedQuery, pagedReloadNonce) {
        if (!pagedMode) return@LaunchedEffect
        val seq = pagedSeq.incrementAndGet()
        pagedLoading = true
        pagedError = null
        pagedPage = 1
        try {
            val result = viewModel.fetchSongsPage(
                query = pagedQuery,
                page = 1,
                pageSize = 60,
                sort = "title",
                direction = "asc",
            )
            if (pagedSeq.get() != seq) return@LaunchedEffect
            pagedSongs = result.songs
            pagedTotal = result.total
            pagedHasMore = result.hasMore
            pagedPage = result.page
        } catch (failure: CancellationException) {
            throw failure
        } catch (failure: Exception) {
            if (pagedSeq.get() != seq) return@LaunchedEffect
            pagedError = failure.message ?: "Could not load the library."
            pagedSongs = emptyList()
            pagedTotal = 0
            pagedHasMore = false
        } finally {
            if (pagedSeq.get() == seq) pagedLoading = false
        }
    }
    fun loadMorePaged() {
        if (!pagedMode || pagedLoading || !pagedHasMore) return
        val seq = pagedSeq.get()
        scope.launch {
            pagedLoading = true
            pagedError = null
            try {
                val next = viewModel.fetchSongsPage(
                    query = pagedQuery,
                    page = pagedPage + 1,
                    pageSize = 60,
                    sort = "title",
                    direction = "asc",
                )
                if (pagedSeq.get() != seq) return@launch
                val seen = pagedSongs.map { it.id }.toSet()
                pagedSongs = pagedSongs + next.songs.filter { it.id !in seen }
                pagedTotal = next.total
                pagedHasMore = next.hasMore
                pagedPage = next.page
            } catch (failure: CancellationException) {
                throw failure
            } catch (failure: Exception) {
                if (pagedSeq.get() == seq) {
                    pagedError = failure.message ?: "Could not load more songs."
                }
            } finally {
                if (pagedSeq.get() == seq) pagedLoading = false
            }
        }
    }
    val localCandidates = remember(viewModel.songs, existingIds, addedIds, searchQuery, pagedMode) {
        if (pagedMode) {
            emptyList()
        } else {
            val available = viewModel.songs.filter { song ->
                song.id !in existingIds || song.id in addedIds
            }
            if (searchQuery.isEmpty) {
                available
            } else {
                available.asSequence()
                    .mapNotNull { song ->
                        val score = scoreSongSearch(song, searchQuery)
                        if (score > 0) song to score else null
                    }
                    .sortedWith(
                        compareByDescending<Pair<Song, Int>> { it.second }
                            .thenByDescending { it.first.externalPopularity ?: -1 }
                            .thenBy { it.first.title.lowercase() },
                    )
                    .map { it.first }
                    .toList()
            }
        }
    }
    val candidates = if (pagedMode) {
        pagedSongs.filter { it.id !in existingIds || it.id in addedIds }
    } else {
        localCandidates
    }
    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Surface(Modifier.fillMaxSize(), color = JestyColors.Background) {
            Column(Modifier.fillMaxSize()) {
                Row(Modifier.fillMaxWidth().padding(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.Close, "Close", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text("Add songs", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                        Text(
                            "${if (pagedMode) pagedTotal else candidates.size} available",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                        )
                    }
                }
                OutlinedTextField(
                    value = query,
                    onValueChange = { query = it },
                    modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
                    placeholder = { Text("Search your library") },
                    leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                    singleLine = true,
                )
                ErrorNote(error)
                ErrorNote(pagedError)
                NoticeNote(viewModel.actionNotice)
                if (pagedMode && pagedLoading && candidates.isEmpty()) {
                    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                        CircularProgressIndicator(color = JestyColors.Accent)
                    }
                } else if (pagedMode && pagedError != null && candidates.isEmpty()) {
                    Box(
                        modifier = Modifier.fillMaxSize().padding(16.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        PillButton(
                            text = "Try again",
                            secondary = true,
                            onClick = { pagedReloadNonce += 1 },
                        )
                    }
                } else if (candidates.isEmpty() && (!pagedMode || !pagedHasMore)) {
                    Text(
                        "No songs left to add.",
                        color = JestyColors.Secondary,
                        fontSize = 13.sp,
                        modifier = Modifier.padding(16.dp),
                    )
                } else {
                    LazyColumn(Modifier.fillMaxSize()) {
                        items(candidates, key = { it.id }) { song ->
                            val alreadyAdded = song.id in addedIds
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .clickable(enabled = !alreadyAdded && busyId == null) {
                                        busyId = song.id
                                        error = null
                                        scope.launch {
                                            try {
                                                viewModel.addSongToPlaylistOnce(playlistId, song.id)
                                                addedIds = addedIds + song.id
                                                onChanged()
                                            } catch (failure: Exception) {
                                                error = failure.message ?: "Could not add that song."
                                            } finally {
                                                busyId = null
                                            }
                                        }
                                    }
                                    .padding(horizontal = 16.dp, vertical = 7.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Artwork(song, viewModel, 44.dp)
                                Spacer(Modifier.width(12.dp))
                                Column(Modifier.weight(1f)) {
                                    Text(song.title, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                    Text(
                                        listOfNotNull(song.artist ?: "Unknown artist", song.album?.takeIf { it.isNotBlank() }).joinToString(" · "),
                                        color = JestyColors.Secondary,
                                        fontSize = 12.sp,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                }
                                Icon(
                                    if (alreadyAdded) Icons.Default.Check else Icons.Default.Add,
                                    contentDescription = if (alreadyAdded) "Added" else "Add",
                                    tint = if (alreadyAdded) JestyColors.Accent else JestyColors.Text,
                                )
                            }
                        }
                        if (pagedMode && pagedHasMore) {
                            item {
                                Box(
                                    modifier = Modifier.fillMaxWidth().padding(12.dp),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    PillButton(
                                        text = if (pagedLoading) "Loading…" else "Load more songs",
                                        secondary = true,
                                        enabled = !pagedLoading,
                                        onClick = { loadMorePaged() },
                                    )
                                }
                            }
                        }
                        item { Spacer(Modifier.height(16.dp)) }
                    }
                }
            }
        }
    }
}

@Composable
fun PlaylistMembersDialog(
    viewModel: JestyViewModel,
    playlistId: String,
    members: List<PlaylistMemberInfo>,
    canManage: Boolean,
    onChanged: () -> Unit,
    onDismiss: () -> Unit,
) {
    var username by remember { mutableStateOf("") }
    var error by remember { mutableStateOf<String?>(null) }
    var busy by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Surface(Modifier.fillMaxSize(), color = JestyColors.Background) {
            Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.Close, "Close", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text("Playlist members", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                        Text("People who can add or remove songs.", color = JestyColors.Secondary, fontSize = 12.sp)
                    }
                }
                ErrorNote(error)
                if (canManage) {
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        OutlinedTextField(
                            value = username,
                            onValueChange = { username = it },
                            modifier = Modifier.weight(1f),
                            label = { Text("Add by username") },
                            singleLine = true,
                        )
                        Spacer(Modifier.width(8.dp))
                        PillButton(
                            text = "Add",
                            icon = Icons.Default.Add,
                            enabled = username.isNotBlank() && !busy,
                            onClick = {
                                busy = true
                                error = null
                                scope.launch {
                                    try {
                                        viewModel.addPlaylistMember(playlistId, username)
                                        username = ""
                                        onChanged()
                                    } catch (failure: Exception) {
                                        error = failure.message ?: "Could not add that member."
                                    } finally {
                                        busy = false
                                    }
                                }
                            },
                        )
                    }
                }
                members.forEach { member ->
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(vertical = 6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(Modifier.weight(1f)) {
                            Text(member.username + if (member.isOwner) " (owner)" else "", color = JestyColors.Text, fontSize = 13.sp)
                        }
                        if (canManage && !member.isOwner) {
                            PillButton(
                                text = "Remove",
                                secondary = true,
                                onClick = {
                                    busy = true
                                    error = null
                                    scope.launch {
                                        try {
                                            viewModel.removePlaylistMember(playlistId, member.userId)
                                            onChanged()
                                        } catch (failure: Exception) {
                                            error = failure.message ?: "Could not remove that member."
                                        } finally {
                                            busy = false
                                        }
                                    }
                                },
                            )
                        }
                    }
                }
            }
        }
    }
}
