package com.jesty.android

import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animate
import androidx.compose.animation.core.spring
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Album
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.ChevronRight
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.DragHandle
import androidx.compose.material.icons.filled.Favorite
import androidx.compose.material.icons.filled.FavoriteBorder
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.Lyrics
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PauseCircle
import androidx.compose.material.icons.filled.Person
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.PlayCircle
import androidx.compose.material.icons.filled.PlaylistAdd
import androidx.compose.material.icons.filled.PlaylistPlay
import androidx.compose.material.icons.filled.Radio
import androidx.compose.material.icons.filled.RemoveCircleOutline
import androidx.compose.material.icons.filled.Send
import androidx.compose.material.icons.filled.Share
import androidx.compose.material.icons.filled.Shuffle
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.filled.ThumbDown
import androidx.compose.material.icons.filled.ThumbUp
import androidx.compose.material3.BottomSheetDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.zIndex
import coil.compose.AsyncImage
import coil.request.ImageRequest
import kotlinx.coroutines.launch
import kotlin.math.max
import kotlin.math.roundToInt

fun formatDuration(seconds: Double): String {
    if (!seconds.isFinite() || seconds < 0) return "0:00"
    val total = seconds.toInt()
    return "%d:%02d".format(total / 60, total % 60)
}

/// Deezer popularity and fan counts: 912K instead of an exact rank.
fun formatCompactCount(value: Long): String {
    val amount = maxOf(0L, value)
    if (amount < 1_000) return amount.toString()
    val units = listOf(
        1_000_000_000L to "B",
        1_000_000L to "M",
        1_000L to "K",
    )
    for ((index, unit) in units.withIndex()) {
        val (threshold, suffix) = unit
        if (amount >= threshold) {
            val scaled = amount.toDouble() / threshold
            val digits = if (scaled >= 10) 0 else 1
            val rounded = String.format(
                java.util.Locale.US,
                if (digits == 0) "%.0f" else "%.1f",
                scaled,
            ).toDouble()
            // 999_700 should read as 1M, not 1000K.
            if (rounded >= 1000 && index > 0) {
                val promoted = rounded / 1000
                val text = String.format(
                    java.util.Locale.US,
                    if (promoted >= 10) "%.0f" else "%.1f",
                    promoted,
                ).removeSuffix(".0")
                return "$text${units[index - 1].second}"
            }
            val text = String.format(
                java.util.Locale.US,
                if (digits == 0) "%.0f" else "%.1f",
                scaled,
            ).removeSuffix(".0")
            return "$text$suffix"
        }
    }
    return amount.toString()
}

fun Int?.compactPopularity(): String? =
    this?.takeIf { it > 0 }?.let { formatCompactCount(it.toLong()) }

fun Long.compactPopularity(): String? =
    takeIf { it > 0 }?.let { formatCompactCount(it) }

fun RadioStation.metaLine(): String {
    val parts = mutableListOf<String>()
    if (!country.isNullOrBlank()) parts.add(country)
    if (!tags.isNullOrBlank()) {
        val top = tags.split(",").map { it.trim() }.filter { it.isNotEmpty() }.take(3).joinToString(", ")
        if (top.isNotEmpty()) parts.add(top)
    }
    if (bitrate > 0) parts.add("$bitrate kbps")
    return if (parts.isEmpty()) "Internet radio" else parts.joinToString(" · ")
}

@Composable
fun JestyLogo(size: Dp = 32.dp) {
    Image(
        painter = painterResource(R.drawable.ic_jesty_logo),
        contentDescription = null,
        modifier = Modifier.size(size),
    )
}

@Composable
fun UserAvatar(
    viewModel: JestyViewModel,
    userId: String?,
    hasAvatar: Boolean,
    size: Dp = 44.dp,
    isOnline: Boolean = false,
    contentDescription: String? = null,
    modifier: Modifier = Modifier,
) {
    val token = viewModel.tokens?.accessToken
    Box(
        modifier = modifier
            .size(size)
            .clip(CircleShape)
            .background(JestyColors.SurfaceElevated),
        contentAlignment = Alignment.Center,
    ) {
        Icon(
            Icons.Default.Person,
            contentDescription = null,
            tint = JestyColors.Muted,
            modifier = Modifier.size(size * 0.4f),
        )
        if (hasAvatar && !userId.isNullOrBlank() && token != null) {
            AsyncImage(
                model = ImageRequest.Builder(LocalContext.current)
                    .data(viewModel.avatarUrl(userId))
                    .addHeader("Authorization", "Bearer $token")
                    .crossfade(true)
                    .build(),
                contentDescription = contentDescription,
                contentScale = ContentScale.Crop,
                modifier = Modifier.fillMaxSize(),
            )
        }
        Box(
            modifier = Modifier
                .matchParentSize()
                .border(
                    width = if (isOnline) 2.dp else 0.5.dp,
                    color = if (isOnline) JestyColors.Accent else JestyColors.Line,
                    shape = CircleShape,
                ),
        )
    }
}

@Composable
fun CircleIconButton(
    icon: ImageVector,
    contentDescription: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    tint: Color = JestyColors.Text,
    iconSize: Dp = 17.dp,
) {
    Box(
        modifier = modifier
            .size(36.dp)
            .clip(CircleShape)
            .background(JestyColors.Surface)
            .border(0.5.dp, JestyColors.Line, CircleShape)
            .clickable(onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Icon(
            icon,
            contentDescription = contentDescription,
            tint = tint,
            modifier = Modifier.size(iconSize),
        )
    }
}

@Composable
fun Artwork(song: Song, viewModel: JestyViewModel, size: Dp = 48.dp) {
    val token = viewModel.tokens?.accessToken
    Box(
        modifier = Modifier
            .size(size)
            .clip(RoundedCornerShape(size * 0.16f))
            .background(JestyColors.SurfaceElevated),
        contentAlignment = Alignment.Center,
    ) {
        if (token != null) {
            AsyncImage(
                model = ImageRequest.Builder(LocalContext.current)
                    .data(viewModel.coverUrl(song.id))
                    .addHeader("Authorization", "Bearer $token")
                    .crossfade(true)
                    .build(),
                contentDescription = song.title,
                contentScale = ContentScale.Crop,
                modifier = Modifier.fillMaxSize(),
            )
        } else {
            Icon(
                Icons.Default.MusicNote,
                contentDescription = null,
                tint = JestyColors.Muted,
                modifier = Modifier.size(size * 0.42f),
            )
        }
    }
}

@Composable
fun JestyTopBar(
    title: String,
    subtitle: String? = null,
    onBack: (() -> Unit)? = null,
    actions: @Composable RowScope.() -> Unit = {},
) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (onBack != null) {
            IconButton(onClick = onBack) {
                Icon(
                    Icons.AutoMirrored.Filled.ArrowBack,
                    contentDescription = "Back",
                    tint = JestyColors.Text,
                )
            }
        }
        Column(Modifier.weight(1f)) {
            Text(
                text = title,
                style = MaterialTheme.typography.headlineSmall,
                fontWeight = FontWeight.Bold,
                color = JestyColors.Text,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            if (!subtitle.isNullOrBlank()) {
                Text(
                    text = subtitle,
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
        Row(verticalAlignment = Alignment.CenterVertically, content = actions)
    }
}

@Composable
fun PillButton(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    secondary: Boolean = false,
    enabled: Boolean = true,
) {
    val background = if (secondary) JestyColors.SurfaceElevated else JestyColors.Accent
    val content = if (secondary) JestyColors.Text else Color.White
    Row(
        modifier = modifier
            .clip(RoundedCornerShape(50))
            .background(if (enabled) background else JestyColors.Surface)
            .clickable(enabled = enabled, onClick = onClick)
            .padding(horizontal = 16.dp, vertical = 9.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        if (icon != null) {
            Icon(icon, contentDescription = null, tint = if (enabled) content else JestyColors.Muted, modifier = Modifier.size(15.dp))
        }
        Text(
            text = text,
            color = if (enabled) content else JestyColors.Muted,
            fontSize = 13.sp,
            fontWeight = FontWeight.SemiBold,
        )
    }
}

@Composable
fun SectionTitle(text: String, modifier: Modifier = Modifier) {
    Text(
        text = text,
        modifier = modifier.padding(start = 16.dp, end = 16.dp, top = 14.dp, bottom = 6.dp),
        color = JestyColors.Text,
        fontSize = 16.sp,
        fontWeight = FontWeight.Bold,
    )
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
fun SongRow(
    song: Song,
    viewModel: JestyViewModel,
    isCurrent: Boolean = false,
    onPlay: () -> Unit,
    onPlayNext: (() -> Unit)? = null,
    onAddToQueue: (() -> Unit)? = null,
    reason: String? = null,
    onRemoveFromPlaylist: (() -> Unit)? = null,
    onDelete: (() -> Unit)? = null,
    onFeedback: ((Song, String) -> Unit)? = null,
) {
    var menuOpen by remember { mutableStateOf(false) }
    var showPlaylists by remember { mutableStateOf(false) }
    var showSend by remember { mutableStateOf(false) }
    var showArtist by remember { mutableStateOf(false) }
    var showAlbum by remember { mutableStateOf<AlbumRecommendation?>(null) }
    var showSimilar by remember { mutableStateOf(false) }
    val liked = song.id in viewModel.likedIds
    val rating = viewModel.ratings[song.id] ?: 0
    val artistName = song.artist?.trim()?.takeIf { it.isNotEmpty() }
    val albumForSong = remember(song.id, song.album, viewModel.songs) {
        albumRecommendationFor(song, viewModel.songs)
    }
    val haptics = LocalHapticFeedback.current
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val density = LocalDensity.current
    val triggerPx = remember(density) { with(density) { 76.dp.toPx() } }
    val limitPx = remember(density) { with(density) { 136.dp.toPx() } }
    var dragOffset by remember(song.id) { mutableFloatStateOf(0f) }
    val canQueue = onAddToQueue != null
    val canNext = onPlayNext != null

    Box(
        modifier = Modifier
            .fillMaxWidth()
            .pointerInput(song.id, canQueue, canNext) {
                var armed = 0
                fun settle() {
                    val from = dragOffset
                    if (from == 0f) return
                    scope.launch {
                        animate(
                            initialValue = from,
                            targetValue = 0f,
                            animationSpec = spring(
                                stiffness = Spring.StiffnessMediumLow,
                                dampingRatio = 0.8f,
                            ),
                        ) { value, _ -> dragOffset = value }
                    }
                }
                detectHorizontalDragGestures(
                    onDragStart = { armed = 0 },
                    onDragEnd = {
                        if (armed == 1 && canQueue) {
                            onAddToQueue?.invoke()
                            haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                        } else if (armed == -1 && canNext) {
                            onPlayNext?.invoke()
                            haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                        }
                        armed = 0
                        settle()
                    },
                    onDragCancel = {
                        armed = 0
                        settle()
                    },
                    onHorizontalDrag = { change, dragAmount ->
                        if (!canQueue && !canNext) return@detectHorizontalDragGestures
                        change.consume()
                        val min = if (canNext) -limitPx else 0f
                        val max = if (canQueue) limitPx else 0f
                        val next = (dragOffset + dragAmount).coerceIn(min, max)
                        dragOffset = next
                        val side = when {
                            next >= triggerPx -> 1
                            next <= -triggerPx -> -1
                            else -> 0
                        }
                        if (side != 0 && armed == 0) {
                            armed = side
                            haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                        } else if (side == 0) {
                            armed = 0
                        }
                    },
                )
            },
    ) {
        if (canQueue) {
            Box(
                modifier = Modifier
                    .matchParentSize()
                    .graphicsLayer { alpha = (dragOffset / triggerPx).coerceIn(0f, 1f) }
                    .background(JestyColors.SwipeQueue)
                    .padding(start = 22.dp),
                contentAlignment = Alignment.CenterStart,
            ) {
                Icon(Icons.Default.PlaylistAdd, contentDescription = null, tint = Color.White, modifier = Modifier.size(20.dp))
            }
        }
        if (canNext) {
            Box(
                modifier = Modifier
                    .matchParentSize()
                    .graphicsLayer { alpha = (-dragOffset / triggerPx).coerceIn(0f, 1f) }
                    .background(JestyColors.SwipeNext)
                    .padding(end = 22.dp),
                contentAlignment = Alignment.CenterEnd,
            ) {
                Icon(Icons.Default.PlaylistPlay, contentDescription = null, tint = Color.White, modifier = Modifier.size(20.dp))
            }
        }
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .graphicsLayer { translationX = dragOffset }
            .background(JestyColors.Background)
            .combinedClickable(
                onClick = onPlay,
                onLongClick = {
                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                    menuOpen = true
                },
            )
            .padding(horizontal = 16.dp, vertical = 7.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Artwork(song, viewModel, 48.dp)
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(
                text = song.title,
                color = if (isCurrent) JestyColors.Accent else JestyColors.Text,
                fontWeight = FontWeight.SemiBold,
                fontSize = 14.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Text(
                text = listOfNotNull(
                    song.artist ?: "Unknown artist",
                    song.album?.takeIf { it.isNotBlank() },
                ).joinToString(" · "),
                color = JestyColors.Secondary,
                fontSize = 12.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            if (!reason.isNullOrBlank()) {
                Text(
                    text = reason,
                    color = JestyColors.Muted,
                    fontSize = 11.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
        song.externalPopularity.compactPopularity()?.let { popularity ->
            Text(
                text = popularity,
                color = JestyColors.Muted,
                fontSize = 11.sp,
                modifier = Modifier.padding(horizontal = 4.dp),
            )
        }
        if (rating > 0) {
            Text("★".repeat(rating), color = JestyColors.Star, fontSize = 11.sp)
        }
        IconButton(onClick = { viewModel.toggleLike(song) }, modifier = Modifier.size(36.dp)) {
            Icon(
                imageVector = if (liked) Icons.Default.Favorite else Icons.Default.FavoriteBorder,
                contentDescription = if (liked) "Remove from liked" else "Like",
                tint = if (liked) JestyColors.Accent else JestyColors.Secondary,
                modifier = Modifier.size(18.dp),
            )
        }
        if (song.durationSeconds != null) {
            Text(
                text = formatDuration((song.durationSeconds ?: 0).toDouble()),
                color = JestyColors.Muted,
                fontSize = 12.sp,
            )
        }
        Box {
            IconButton(onClick = { menuOpen = true }, modifier = Modifier.size(34.dp)) {
                Icon(
                    Icons.Default.MoreVert,
                    contentDescription = "Song actions",
                    tint = JestyColors.Secondary,
                    modifier = Modifier.size(18.dp),
                )
            }
            DropdownMenu(
                expanded = menuOpen,
                onDismissRequest = {
                    menuOpen = false
                    showPlaylists = false
                },
                containerColor = JestyColors.SurfaceElevated,
            ) {
                if (showPlaylists) {
                    DropdownMenuItem(
                        text = { Text("Back", color = JestyColors.Text) },
                        onClick = { showPlaylists = false },
                        leadingIcon = { Icon(Icons.AutoMirrored.Filled.ArrowBack, null, tint = JestyColors.Secondary) },
                    )
                    viewModel.playlists.forEach { playlist ->
                        DropdownMenuItem(
                            text = { Text(playlist.name, color = JestyColors.Text) },
                            onClick = {
                                menuOpen = false
                                showPlaylists = false
                                viewModel.addSongToPlaylist(song.id, playlist.id)
                            },
                            leadingIcon = { Icon(Icons.Default.PlaylistAdd, null, tint = JestyColors.Secondary) },
                        )
                    }
                } else {
                    if (onPlayNext != null) {
                        DropdownMenuItem(
                            text = { Text("Play next", color = JestyColors.Text) },
                            onClick = {
                                menuOpen = false
                                onPlayNext()
                            },
                            leadingIcon = { Icon(Icons.Default.PlaylistPlay, null, tint = JestyColors.Secondary) },
                        )
                    }
                    if (onAddToQueue != null) {
                        DropdownMenuItem(
                            text = { Text("Add to queue", color = JestyColors.Text) },
                            onClick = {
                                menuOpen = false
                                onAddToQueue()
                            },
                            leadingIcon = { Icon(Icons.Default.Add, null, tint = JestyColors.Secondary) },
                        )
                    }
                    DropdownMenuItem(
                        text = { Text(if (liked) "Remove from liked" else "Like", color = JestyColors.Text) },
                        onClick = {
                            menuOpen = false
                            viewModel.toggleLike(song)
                        },
                        leadingIcon = {
                            Icon(
                                if (liked) Icons.Default.Favorite else Icons.Default.FavoriteBorder,
                                null,
                                tint = JestyColors.Secondary,
                            )
                        },
                    )
                    DropdownMenuItem(
                        text = { Text("Similar songs", color = JestyColors.Text) },
                        onClick = {
                            menuOpen = false
                            showSimilar = true
                        },
                        leadingIcon = { Icon(Icons.Default.AutoAwesome, null, tint = JestyColors.Secondary) },
                    )
                    if (artistName != null) {
                        DropdownMenuItem(
                            text = { Text("Open artist", color = JestyColors.Text) },
                            onClick = {
                                menuOpen = false
                                showArtist = true
                            },
                            leadingIcon = { Icon(Icons.Default.Person, null, tint = JestyColors.Secondary) },
                        )
                    }
                    if (albumForSong != null) {
                        DropdownMenuItem(
                            text = { Text("Open album", color = JestyColors.Text) },
                            onClick = {
                                menuOpen = false
                                showAlbum = albumForSong
                            },
                            leadingIcon = { Icon(Icons.Default.Album, null, tint = JestyColors.Secondary) },
                        )
                    }
                    DropdownMenuItem(
                        text = { Text("Send to a friend", color = JestyColors.Text) },
                        onClick = {
                            menuOpen = false
                            showSend = true
                        },
                        leadingIcon = { Icon(Icons.Default.Send, null, tint = JestyColors.Secondary) },
                    )
                    DropdownMenuItem(
                        text = { Text("Share", color = JestyColors.Text) },
                        onClick = {
                            menuOpen = false
                            val text = listOfNotNull(song.title, song.artist, song.album).joinToString(" — ")
                            shareText(context, song.title, text)
                        },
                        leadingIcon = { Icon(Icons.Default.Share, null, tint = JestyColors.Secondary) },
                    )
                    if (onFeedback != null) {
                        DropdownMenuItem(
                            text = { Text("More like this", color = JestyColors.Text) },
                            onClick = {
                                menuOpen = false
                                onFeedback(song, "more")
                            },
                            leadingIcon = { Icon(Icons.Default.ThumbUp, null, tint = JestyColors.Secondary) },
                        )
                        DropdownMenuItem(
                            text = { Text("Not for me", color = JestyColors.Text) },
                            onClick = {
                                menuOpen = false
                                onFeedback(song, "less")
                            },
                            leadingIcon = { Icon(Icons.Default.ThumbDown, null, tint = JestyColors.Secondary) },
                        )
                    }
                    if (onRemoveFromPlaylist != null) {
                        DropdownMenuItem(
                            text = { Text("Remove from playlist", color = JestyColors.Accent) },
                            onClick = {
                                menuOpen = false
                                onRemoveFromPlaylist()
                            },
                            leadingIcon = { Icon(Icons.Default.RemoveCircleOutline, null, tint = JestyColors.Accent) },
                        )
                    }
                    if (onDelete != null) {
                        DropdownMenuItem(
                            text = { Text("Delete", color = JestyColors.Accent) },
                            onClick = {
                                menuOpen = false
                                onDelete()
                            },
                            leadingIcon = { Icon(Icons.Default.Delete, null, tint = JestyColors.Accent) },
                        )
                    }
                    HorizontalDivider(color = JestyColors.Line)
                    Row(
                        modifier = Modifier
                            .width(252.dp)
                            .padding(horizontal = 12.dp, vertical = 4.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = "Rate",
                            color = JestyColors.Text,
                            fontSize = 14.sp,
                            modifier = Modifier.padding(start = 4.dp),
                        )
                        Spacer(Modifier.weight(1f))
                        for (stars in 1..5) {
                            Box(
                                modifier = Modifier
                                    .size(34.dp)
                                    .clip(CircleShape)
                                    .clickable {
                                        menuOpen = false
                                        // Tapping the current rating clears it.
                                        viewModel.setRating(song, if (rating == stars) 0 else stars)
                                    },
                                contentAlignment = Alignment.Center,
                            ) {
                                Icon(
                                    Icons.Default.Star,
                                    contentDescription = if (stars == rating) "Clear rating" else "Rate $stars stars",
                                    tint = if (stars <= rating) JestyColors.Star else JestyColors.Muted,
                                    modifier = Modifier.size(20.dp),
                                )
                            }
                        }
                    }
                    if (viewModel.playlists.isNotEmpty()) {
                        HorizontalDivider(color = JestyColors.Line)
                        DropdownMenuItem(
                            text = { Text("Add to playlist", color = JestyColors.Text) },
                            onClick = { showPlaylists = true },
                            leadingIcon = { Icon(Icons.Default.PlaylistAdd, null, tint = JestyColors.Secondary) },
                            trailingIcon = { Icon(Icons.Default.ChevronRight, null, tint = JestyColors.Secondary) },
                        )
                    }
                }
            }
        }
    }
    }
    if (showSend) {
        SendCardDialog(
            viewModel = viewModel,
            kind = "song",
            title = song.title,
            subtitle = song.artist ?: "Unknown artist",
            songId = song.id,
        ) { showSend = false }
    }
    if (showArtist && artistName != null) {
        ArtistDialog(viewModel, artistName) { showArtist = false }
    }
    showAlbum?.let { album ->
        AlbumDetailDialog(viewModel, album) { showAlbum = null }
    }
    if (showSimilar) {
        SimilarSongsDialog(viewModel, song) { showSimilar = false }
    }
}

@Composable
fun PlayerBar(viewModel: JestyViewModel, onOpen: () -> Unit) {
    val player = viewModel.player
    val song = player.currentSong
    val station = player.radioStation
    if (song == null && !player.isRadio) return
    val progress = if (player.duration > 0) {
        (player.position / player.duration).toFloat().coerceIn(0f, 1f)
    } else {
        0f
    }
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .background(JestyColors.Surface)
            .clickable(onClick = onOpen),
    ) {
        LinearProgressIndicator(
            progress = { progress },
            modifier = Modifier
                .fillMaxWidth()
                .height(2.dp),
            color = JestyColors.Accent,
            trackColor = JestyColors.Line,
        )
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (player.isRadio) {
                Box(
                    modifier = Modifier
                        .size(44.dp)
                        .clip(RoundedCornerShape(8.dp))
                        .background(JestyColors.SurfaceElevated),
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(Icons.Default.Radio, null, tint = JestyColors.Muted)
                }
            } else if (song != null) {
                Artwork(song, viewModel, 44.dp)
            }
            Spacer(Modifier.width(10.dp))
            Column(Modifier.weight(1f)) {
                Text(
                    text = song?.title ?: station?.name ?: "",
                    color = JestyColors.Text,
                    fontWeight = FontWeight.SemiBold,
                    fontSize = 13.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    text = song?.artist ?: station?.metaLine() ?: "",
                    color = JestyColors.Secondary,
                    fontSize = 11.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            if (player.radioDjSpeaking) {
                Row(
                    modifier = Modifier
                        .clip(RoundedCornerShape(6.dp))
                        .background(JestyColors.Accent)
                        .clickable { player.muteRadioDj() }
                        .padding(horizontal = 6.dp, vertical = 3.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    Box(
                        Modifier
                            .size(5.dp)
                            .clip(CircleShape)
                            .background(Color.White),
                    )
                    Text("LIVE", color = Color.White, fontSize = 9.sp, fontWeight = FontWeight.Bold)
                }
                Spacer(Modifier.width(4.dp))
            }
            if (!player.isRadio) {
                IconButton(
                    onClick = { player.toggleShuffle() },
                    enabled = player.canShuffle,
                    modifier = Modifier.size(34.dp),
                ) {
                    Icon(
                        Icons.Default.Shuffle,
                        contentDescription = "Shuffle",
                        tint = if (player.shuffle) JestyColors.Accent else JestyColors.Secondary,
                        modifier = Modifier.size(16.dp),
                    )
                }
            }
            IconButton(onClick = { player.previous() }, modifier = Modifier.size(34.dp)) {
                Icon(Icons.Default.SkipPrevious, "Previous", tint = JestyColors.Text, modifier = Modifier.size(22.dp))
            }
            IconButton(onClick = { player.togglePlayPause() }, modifier = Modifier.size(40.dp)) {
                Icon(
                    imageVector = if (player.isPlaying) Icons.Default.Pause else Icons.Default.PlayArrow,
                    contentDescription = "Play or pause",
                    tint = JestyColors.Text,
                    modifier = Modifier.size(26.dp),
                )
            }
            IconButton(onClick = { player.next() }, modifier = Modifier.size(34.dp)) {
                Icon(Icons.Default.SkipNext, "Next", tint = JestyColors.Text, modifier = Modifier.size(22.dp))
            }
            if (!player.isRadio && song != null) {
                IconButton(onClick = { viewModel.toggleLike(song) }, modifier = Modifier.size(34.dp)) {
                    val liked = song.id in viewModel.likedIds
                    Icon(
                        if (liked) Icons.Default.Favorite else Icons.Default.FavoriteBorder,
                        contentDescription = "Like",
                        tint = if (liked) JestyColors.Accent else JestyColors.Secondary,
                        modifier = Modifier.size(17.dp),
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun JestySheet(
    onDismiss: () -> Unit,
    heightFraction: Float = 0.9f,
    content: @Composable ColumnScope.() -> Unit,
) {
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        containerColor = JestyColors.Background,
        contentColor = JestyColors.Text,
        dragHandle = { BottomSheetDefaults.DragHandle(color = JestyColors.Muted) },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .fillMaxHeight(heightFraction),
            content = content,
        )
    }
}

@Composable
fun NowPlayingDialog(viewModel: JestyViewModel, onDismiss: () -> Unit) {
    val lyricSong = viewModel.player.currentSong
    var showLyrics by remember(lyricSong?.id) { mutableStateOf(false) }
    var showArtist by remember(lyricSong?.id) { mutableStateOf(false) }
    var showAlbum by remember(lyricSong?.id) { mutableStateOf<AlbumRecommendation?>(null) }
    val artistName = lyricSong?.artist?.trim()?.takeIf { it.isNotEmpty() }
    val albumForSong = remember(lyricSong?.id, lyricSong?.album, viewModel.songs) {
        lyricSong?.let { albumRecommendationFor(it, viewModel.songs) }
    }
    JestySheet(onDismiss = onDismiss, heightFraction = 0.9f) {
        val player = viewModel.player
        val song = player.currentSong
        val station = player.radioStation
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(top = 16.dp),
        ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 16.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.KeyboardArrowDown, "Close now playing", tint = JestyColors.Text)
                    }
                    Spacer(Modifier.weight(1f))
                    if (song != null && !player.isRadio) {
                        val liked = song.id in viewModel.likedIds
                        IconButton(onClick = { viewModel.toggleLike(song) }) {
                            Icon(
                                if (liked) Icons.Default.Favorite else Icons.Default.FavoriteBorder,
                                contentDescription = "Like",
                                tint = if (liked) JestyColors.Accent else JestyColors.Text,
                            )
                        }
                    }
                }
                if (song == null && !player.isRadio) {
                    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                        Text("Nothing is playing right now.", color = JestyColors.Secondary)
                    }
                } else {
                    Column(
                        modifier = Modifier
                            .fillMaxSize()
                            .verticalScroll(rememberScrollState())
                            .padding(horizontal = 22.dp),
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        Spacer(Modifier.height(6.dp))
                        if (player.isRadio) {
                            Box(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .aspectRatio(1f)
                                    .clip(RoundedCornerShape(20.dp))
                                    .background(JestyColors.SurfaceElevated),
                                contentAlignment = Alignment.Center,
                            ) {
                                Icon(Icons.Default.Radio, null, tint = JestyColors.Muted, modifier = Modifier.size(96.dp))
                            }
                        } else if (song != null) {
                            Artwork(song, viewModel, 280.dp)
                        }
                        Spacer(Modifier.height(18.dp))
                        Text(
                            text = song?.title ?: station?.name ?: "",
                            color = JestyColors.Text,
                            fontSize = 20.sp,
                            fontWeight = FontWeight.Bold,
                            textAlign = TextAlign.Center,
                            maxLines = 2,
                            overflow = TextOverflow.Ellipsis,
                        )
                        Text(
                            text = song?.artist ?: station?.metaLine() ?: "",
                            color = if (artistName != null && !player.isRadio) JestyColors.Accent else JestyColors.Secondary,
                            fontSize = 14.sp,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = if (artistName != null && !player.isRadio) {
                                Modifier.clickable { showArtist = true }
                            } else {
                                Modifier
                            },
                        )
                        if (song?.album?.isNotBlank() == true) {
                            Text(
                                song.album ?: "",
                                color = JestyColors.Muted,
                                fontSize = 12.sp,
                                maxLines = 1,
                                modifier = if (albumForSong != null) {
                                    Modifier.clickable { showAlbum = albumForSong }
                                } else {
                                    Modifier
                                },
                            )
                        }
                        if (player.radioDjSpeaking) {
                            Spacer(Modifier.height(10.dp))
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .clip(RoundedCornerShape(10.dp))
                                    .background(JestyColors.SurfaceElevated)
                                    .clickable { player.muteRadioDj() }
                                    .padding(horizontal = 12.dp, vertical = 8.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Box(
                                    Modifier
                                        .size(8.dp)
                                        .clip(CircleShape)
                                        .background(JestyColors.Accent),
                                )
                                Spacer(Modifier.width(8.dp))
                                Column(Modifier.weight(1f)) {
                                    Text(
                                        "LIVE" + (player.radioDjVoiceLabel?.let { " · $it" } ?: ""),
                                        color = JestyColors.Text,
                                        fontWeight = FontWeight.Bold,
                                        fontSize = 12.sp,
                                    )
                                    player.radioDjScript?.let { script ->
                                        Text(
                                            script,
                                            color = JestyColors.Secondary,
                                            fontSize = 12.sp,
                                            maxLines = 2,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                    }
                                }
                                Text("Mute", color = JestyColors.Accent, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                            }
                        }
                        if (song != null && !player.isRadio && !viewModel.party.isFollowing) {
                            Spacer(Modifier.height(10.dp))
                            Row(
                                modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                UpNextTuner.entries.forEach { tuner ->
                                    PillButton(
                                        text = tuner.label,
                                        secondary = player.upNextTuner != tuner,
                                        onClick = { player.tuneUpNext(tuner) },
                                    )
                                }
                            }
                        }
                        Spacer(Modifier.height(16.dp))
                        if (player.isRadio) {
                            Text("LIVE", color = JestyColors.Secondary, fontWeight = FontWeight.Bold, letterSpacing = 2.sp)
                        } else {
                            var sliderValue by remember(song?.id) { mutableStateOf(player.position.toFloat()) }
                            var dragging by remember { mutableStateOf(false) }
                            LaunchedEffect(player.position) {
                                if (!dragging) sliderValue = player.position.toFloat()
                            }
                            Slider(
                                value = sliderValue,
                                onValueChange = {
                                    dragging = true
                                    sliderValue = it
                                },
                                onValueChangeFinished = {
                                    dragging = false
                                    player.seekTo(sliderValue.toDouble())
                                },
                                valueRange = 0f..max(1f, player.duration.toFloat()),
                                colors = SliderDefaults.colors(
                                    thumbColor = JestyColors.Text,
                                    activeTrackColor = JestyColors.Accent,
                                    inactiveTrackColor = JestyColors.Line,
                                ),
                            )
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(formatDuration(sliderValue.toDouble()), color = JestyColors.Muted, fontSize = 11.sp)
                                Text(formatDuration(player.duration), color = JestyColors.Muted, fontSize = 11.sp)
                            }
                        }
                        Spacer(Modifier.height(8.dp))
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(18.dp, Alignment.CenterHorizontally),
                        ) {
                            if (!player.isRadio) {
                                Box(
                                    modifier = Modifier
                                        .size(width = 40.dp, height = 44.dp)
                                        .clip(RoundedCornerShape(10.dp))
                                        .clickable(enabled = player.canShuffle) { player.toggleShuffle() },
                                    contentAlignment = Alignment.Center,
                                ) {
                                    Icon(
                                        Icons.Default.Shuffle,
                                        contentDescription = "Shuffle",
                                        tint = if (player.shuffle) JestyColors.Accent else JestyColors.Secondary,
                                        modifier = Modifier.size(19.dp),
                                    )
                                }
                            }
                            IconButton(onClick = { player.previous() }, modifier = Modifier.size(44.dp)) {
                                Icon(Icons.Default.SkipPrevious, "Previous", tint = JestyColors.Text, modifier = Modifier.size(24.dp))
                            }
                            IconButton(onClick = { player.togglePlayPause() }, modifier = Modifier.size(64.dp)) {
                                Icon(
                                    imageVector = if (player.isPlaying) Icons.Default.PauseCircle else Icons.Default.PlayCircle,
                                    contentDescription = "Play or pause",
                                    tint = JestyColors.Text,
                                    modifier = Modifier.size(64.dp),
                                )
                            }
                            IconButton(onClick = { player.next() }, modifier = Modifier.size(44.dp)) {
                                Icon(Icons.Default.SkipNext, "Next", tint = JestyColors.Text, modifier = Modifier.size(24.dp))
                            }
                            if (!player.isRadio) {
                                if (song != null) {
                                    Box(
                                        modifier = Modifier
                                            .size(width = 40.dp, height = 44.dp)
                                            .clip(RoundedCornerShape(10.dp))
                                            .clickable { showLyrics = true },
                                        contentAlignment = Alignment.Center,
                                    ) {
                                        Icon(
                                            Icons.Default.Lyrics,
                                            contentDescription = "Lyrics",
                                            tint = JestyColors.Secondary,
                                            modifier = Modifier.size(21.dp),
                                        )
                                    }
                                } else {
                                    Spacer(Modifier.size(width = 40.dp, height = 44.dp))
                                }
                            }
                        }
                        player.error?.let { message ->
                            Text(message, color = JestyColors.Accent, fontSize = 12.sp)
                        }
                        if (!player.isRadio && player.queue.isNotEmpty()) {
                            Spacer(Modifier.height(16.dp))
                            val queueRowHeightPx = with(LocalDensity.current) { 52.dp.toPx() }
                            var draggingIndex by remember { mutableStateOf<Int?>(null) }
                            var dragTranslation by remember { mutableFloatStateOf(0f) }
                            Column(Modifier.fillMaxWidth()) {
                                Row(verticalAlignment = Alignment.CenterVertically) {
                                    Text("Queue", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 16.sp)
                                    Spacer(Modifier.weight(1f))
                                    Text(
                                        "${player.queueIndex + 1} of ${player.queue.size}",
                                        color = JestyColors.Muted,
                                        fontSize = 12.sp,
                                    )
                                }
                                Spacer(Modifier.height(8.dp))
                                player.queue.forEachIndexed { index, queued ->
                                    val current = index == player.queueIndex
                                    var queueMenuOpen by remember(queued.id, index) { mutableStateOf(false) }
                                    Row(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .zIndex(if (draggingIndex == index) 1f else 0f)
                                            .graphicsLayer {
                                                translationY = if (draggingIndex == index) dragTranslation else 0f
                                            }
                                            .clickable { player.playQueueIndex(index) }
                                            .padding(vertical = 6.dp),
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Text(
                                            "${index + 1}",
                                            color = JestyColors.Muted,
                                            fontSize = 12.sp,
                                            modifier = Modifier.width(24.dp),
                                        )
                                        Column(Modifier.weight(1f)) {
                                            Text(
                                                queued.title,
                                                color = if (current) JestyColors.Accent else JestyColors.Text,
                                                fontWeight = FontWeight.SemiBold,
                                                fontSize = 13.sp,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                            Text(
                                                queued.artist ?: "Unknown artist",
                                                color = JestyColors.Secondary,
                                                fontSize = 11.sp,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                        }
                                        if (queued.id in viewModel.likedIds) {
                                            Icon(Icons.Default.Favorite, null, tint = JestyColors.Accent, modifier = Modifier.size(12.dp))
                                        }
                                        if (!current && !viewModel.party.isFollowing) {
                                            Box {
                                                IconButton(onClick = { queueMenuOpen = true }, modifier = Modifier.size(32.dp)) {
                                                    Icon(Icons.Default.MoreVert, "Queue actions", tint = JestyColors.Secondary, modifier = Modifier.size(18.dp))
                                                }
                                                DropdownMenu(
                                                    expanded = queueMenuOpen,
                                                    onDismissRequest = { queueMenuOpen = false },
                                                    containerColor = JestyColors.SurfaceElevated,
                                                ) {
                                                    if (index > 0) {
                                                        DropdownMenuItem(
                                                            text = { Text("Move up", color = JestyColors.Text) },
                                                            onClick = {
                                                                queueMenuOpen = false
                                                                player.moveQueueItemAt(index, index - 1)
                                                            },
                                                        )
                                                    }
                                                    if (index < player.queue.size - 1) {
                                                        DropdownMenuItem(
                                                            text = { Text("Move down", color = JestyColors.Text) },
                                                            onClick = {
                                                                queueMenuOpen = false
                                                                player.moveQueueItemAt(index, index + 1)
                                                            },
                                                        )
                                                    }
                                                    DropdownMenuItem(
                                                        text = { Text("Replace with another", color = JestyColors.Text) },
                                                        onClick = {
                                                            queueMenuOpen = false
                                                            player.replaceInQueue(queued.id)
                                                        },
                                                    )
                                                    DropdownMenuItem(
                                                        text = { Text("Remove from queue", color = JestyColors.Accent) },
                                                        onClick = {
                                                            queueMenuOpen = false
                                                            player.removeFromQueue(queued.id)
                                                        },
                                                    )
                                                }
                                            }
                                        }
                                        if (!viewModel.party.isFollowing) {
                                            Box(
                                                modifier = Modifier
                                                    .size(34.dp)
                                                    .pointerInput(queued.id, index, player.queue.size) {
                                                        detectVerticalDragGestures(
                                                            onDragStart = {
                                                                draggingIndex = index
                                                                dragTranslation = 0f
                                                            },
                                                            onVerticalDrag = { change, dragAmount ->
                                                                change.consume()
                                                                dragTranslation += dragAmount
                                                            },
                                                            onDragEnd = {
                                                                val shift = (dragTranslation / queueRowHeightPx).roundToInt()
                                                                val target = (index + shift).coerceIn(0, player.queue.size - 1)
                                                                if (target != index) player.moveQueueItemAt(index, target)
                                                                draggingIndex = null
                                                                dragTranslation = 0f
                                                            },
                                                            onDragCancel = {
                                                                draggingIndex = null
                                                                dragTranslation = 0f
                                                            },
                                                        )
                                                    },
                                                contentAlignment = Alignment.Center,
                                            ) {
                                                Icon(
                                                    Icons.Default.DragHandle,
                                                    contentDescription = "Reorder ${queued.title}",
                                                    tint = JestyColors.Muted,
                                                    modifier = Modifier.size(18.dp),
                                                )
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        Spacer(Modifier.height(24.dp))
                    }
                }
            }
        }
    if (showLyrics && lyricSong != null) {
        LyricsDialog(viewModel, lyricSong) { showLyrics = false }
    }
    if (showArtist && artistName != null) {
        ArtistDialog(viewModel, artistName) { showArtist = false }
    }
    showAlbum?.let { album ->
        AlbumDetailDialog(viewModel, album) { showAlbum = null }
    }
}

@Composable
fun ErrorNote(message: String?) {
    if (message.isNullOrBlank()) return
    Text(
        text = message,
        color = JestyColors.Accent,
        fontSize = 12.sp,
        modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
    )
}

@Composable
fun NoticeNote(message: String?) {
    if (message.isNullOrBlank()) return
    Text(
        text = message,
        color = JestyColors.Success,
        fontSize = 12.sp,
        modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
    )
}
