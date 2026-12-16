package com.jesty.android

import android.content.Intent
import android.net.Uri
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Send
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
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
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import coil.compose.AsyncImage
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun FriendsScreen(viewModel: JestyViewModel) {
    var refreshing by remember { mutableStateOf(false) }
    val refreshScope = rememberCoroutineScope()
    var showMessages by remember { mutableStateOf(false) }
    var selectedPerson by remember { mutableStateOf<MessagePerson?>(null) }

    LaunchedEffect(Unit) {
        while (isActive) {
            viewModel.loadFriends()
            delay(15_000)
        }
    }

    PullToRefreshBox(
        isRefreshing = refreshing,
        onRefresh = {
            refreshing = true
            refreshScope.launch {
                viewModel.refreshFriendsNow()
                refreshing = false
            }
        },
        modifier = Modifier.fillMaxSize(),
    ) {
    Column(Modifier.fillMaxSize()) {
        JestyTopBar(
            title = "Friends",
            subtitle = if (viewModel.friends.isEmpty()) "Nobody else is online" else
                "${viewModel.friends.size} listener${if (viewModel.friends.size == 1) "" else "s"} online",
            actions = {
                IconButton(onClick = { showMessages = true }) {
                    Box {
                        Icon(
                            Icons.Default.Send,
                            contentDescription = "Messages",
                            tint = JestyColors.Text,
                        )
                        if (viewModel.unreadMessages > 0) {
                            Text(
                                text = viewModel.unreadMessages.toString(),
                                color = Color.White,
                                fontSize = 8.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier
                                    .align(Alignment.TopEnd)
                                    .clip(CircleShape)
                                    .background(JestyColors.Accent)
                                    .padding(horizontal = 4.dp),
                            )
                        }
                    }
                }
                IconButton(onClick = { viewModel.loadFriends() }) {
                    Icon(Icons.Default.Refresh, "Refresh", tint = JestyColors.Text)
                }
            },
        )
        ErrorNote(viewModel.friendsError)
        ErrorNote(viewModel.socialError)
        NoticeNote(viewModel.socialNotice)
        if (viewModel.friendsLoading && viewModel.friends.isEmpty()) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                CircularProgressIndicator(color = JestyColors.Accent)
            }
        } else if (viewModel.friends.isEmpty()) {
            Text(
                text = "When you open Jesty on another device, everyone listening shows up here.",
                color = JestyColors.Secondary,
                fontSize = 13.sp,
                modifier = Modifier.padding(16.dp),
            )
        } else {
            LazyColumn(Modifier.fillMaxSize()) {
                items(viewModel.friends, key = { it.userId }) { user ->
                    val unread = viewModel.messageThreads.firstOrNull { it.person.userId == user.userId }?.unreadCount ?: 0
                    val isSelf = user.userId == viewModel.tokens?.userId
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable(enabled = !isSelf) {
                                selectedPerson = MessagePerson(
                                    userId = user.userId,
                                    username = user.username,
                                    hasAvatar = user.hasAvatar,
                                    isOnline = user.isOnline,
                                )
                            }
                            .padding(horizontal = 16.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Box(contentAlignment = Alignment.BottomEnd) {
                            Box(
                                modifier = Modifier
                                    .size(42.dp)
                                    .clip(CircleShape)
                                    .background(JestyColors.SurfaceElevated),
                                contentAlignment = Alignment.Center,
                            ) {
                                Text(
                                    text = user.username.take(1).uppercase().ifEmpty { "?" },
                                    color = JestyColors.Text,
                                    fontWeight = FontWeight.Bold,
                                )
                            }
                            if (user.isOnline) {
                                Box(
                                    modifier = Modifier
                                        .size(11.dp)
                                        .clip(CircleShape)
                                        .background(JestyColors.Success),
                                )
                            }
                        }
                        Spacer(Modifier.width(12.dp))
                        Column(Modifier.weight(1f)) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Text(
                                    text = if (isSelf) "${user.username} (you)" else user.username,
                                    color = JestyColors.Text,
                                    fontWeight = FontWeight.SemiBold,
                                    fontSize = 14.sp,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                if (unread > 0) {
                                    Spacer(Modifier.width(6.dp))
                                    Text(
                                        text = unread.toString(),
                                        color = Color.White,
                                        fontSize = 9.sp,
                                        fontWeight = FontWeight.Bold,
                                        modifier = Modifier
                                            .clip(RoundedCornerShape(50))
                                            .background(JestyColors.Accent)
                                            .padding(horizontal = 6.dp, vertical = 1.dp),
                                    )
                                }
                            }
                            val detail = when {
                                user.songTitle != null && user.songArtist != null -> "${user.songTitle} · ${user.songArtist}"
                                user.songTitle != null -> user.songTitle ?: ""
                                user.isOnline -> "Online"
                                else -> "Offline"
                            }
                            Text(detail, color = JestyColors.Secondary, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        }
                    }
                }
                item { Spacer(Modifier.height(16.dp)) }
            }
        }
    }
    }

    if (showMessages) {
        ThreadsDialog(viewModel, onOpen = { person ->
            showMessages = false
            selectedPerson = person
        }) { showMessages = false }
    }
    selectedPerson?.let { person ->
        ConversationDialog(viewModel, person) { selectedPerson = null }
    }
}

@Composable
private fun ThreadsDialog(
    viewModel: JestyViewModel,
    onOpen: (MessagePerson) -> Unit,
    onDismiss: () -> Unit,
) {
    LaunchedEffect(Unit) { viewModel.loadMessageThreads() }
    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Surface(Modifier.fillMaxSize(), color = JestyColors.Background) {
            Column(Modifier.fillMaxSize()) {
                Row(
                    modifier = Modifier.fillMaxWidth().padding(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.Close, "Close", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text("Messages", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                        Text("Chat with your friends", color = JestyColors.Secondary, fontSize = 12.sp)
                    }
                }
                ErrorNote(viewModel.socialError)
                if (viewModel.messageThreads.isEmpty()) {
                    Text(
                        "No messages yet. Open a friend to say hello.",
                        color = JestyColors.Secondary,
                        fontSize = 13.sp,
                        modifier = Modifier.padding(16.dp),
                    )
                } else {
                    LazyColumn(Modifier.fillMaxSize()) {
                        items(viewModel.messageThreads, key = { it.person.userId }) { thread ->
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .clickable { onOpen(thread.person) }
                                    .padding(horizontal = 16.dp, vertical = 10.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(42.dp)
                                        .clip(CircleShape)
                                        .background(JestyColors.SurfaceElevated),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    Text(thread.person.username.take(1).uppercase(), color = JestyColors.Text, fontWeight = FontWeight.Bold)
                                }
                                Spacer(Modifier.width(12.dp))
                                Column(Modifier.weight(1f)) {
                                    Text(thread.person.username, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                                    Text(
                                        text = threadPreview(thread.lastMessage),
                                        color = JestyColors.Secondary,
                                        fontSize = 12.sp,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                }
                                if (thread.unreadCount > 0) {
                                    Text(
                                        thread.unreadCount.toString(),
                                        color = Color.White,
                                        fontSize = 10.sp,
                                        fontWeight = FontWeight.Bold,
                                        modifier = Modifier
                                            .clip(CircleShape)
                                            .background(JestyColors.Accent)
                                            .padding(horizontal = 6.dp, vertical = 2.dp),
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

private fun threadPreview(message: ChatMessage?): String {
    if (message == null) return "No messages yet"
    return when (message.kind) {
        "song" -> "🎵 ${message.song?.title ?: "A song"}"
        "artist" -> "🎤 ${message.artist ?: "An artist"}"
        "album" -> "💿 ${message.album ?: "An album"}"
        "playlist" -> "📃 ${message.playlistName ?: "A playlist"}"
        else -> message.text ?: ""
    }
}

@Composable
private fun ConversationDialog(
    viewModel: JestyViewModel,
    person: MessagePerson,
    onDismiss: () -> Unit,
) {
    var messages by remember(person.userId) { mutableStateOf<List<ChatMessage>>(emptyList()) }
    var loading by remember { mutableStateOf(true) }
    var error by remember { mutableStateOf<String?>(null) }
    var composer by remember { mutableStateOf("") }
    var sending by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()

    fun reload() {
        scope.launch {
            loading = messages.isEmpty()
            try {
                messages = viewModel.fetchConversation(person.userId)
                error = null
            } catch (failure: Exception) {
                error = failure.message ?: "Could not load this conversation."
            } finally {
                loading = false
            }
        }
    }

    LaunchedEffect(person.userId) { reload() }

    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Surface(Modifier.fillMaxSize(), color = JestyColors.Background) {
            Column(Modifier.fillMaxSize().padding(12.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.Close, "Close", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text(person.username, color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 18.sp)
                        Text(if (person.isOnline) "Online" else "Offline", color = JestyColors.Secondary, fontSize = 12.sp)
                    }
                }
                ErrorNote(error)
                ErrorNote(viewModel.socialError)
                NoticeNote(viewModel.socialNotice)
                Box(Modifier.weight(1f).fillMaxWidth()) {
                    if (loading && messages.isEmpty()) {
                        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                            CircularProgressIndicator(color = JestyColors.Accent)
                        }
                    } else if (messages.isEmpty()) {
                        Text(
                            "Say hello or send a song card.",
                            color = JestyColors.Secondary,
                            fontSize = 13.sp,
                            modifier = Modifier.padding(16.dp),
                        )
                    } else {
                        LazyColumn(
                            modifier = Modifier.fillMaxSize(),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            items(messages, key = { it.id }) { message ->
                                MessageBubble(viewModel, message, isOwn = message.sender.userId == viewModel.tokens?.userId)
                            }
                        }
                    }
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    OutlinedTextField(
                        value = composer,
                        onValueChange = { composer = it },
                        modifier = Modifier.weight(1f),
                        placeholder = { Text("Message") },
                        maxLines = 3,
                    )
                    IconButton(
                        enabled = !sending && composer.isNotBlank(),
                        onClick = {
                            val text = composer.trim()
                            composer = ""
                            sending = true
                            viewModel.sendCardToFriends(
                                recipientIds = listOf(person.userId),
                                kind = "text",
                                note = text,
                            ) { ok ->
                                sending = false
                                if (ok) reload()
                            }
                        },
                    ) {
                        if (sending) {
                            CircularProgressIndicator(color = JestyColors.Accent, modifier = Modifier.size(20.dp))
                        } else {
                            Icon(Icons.Default.Send, "Send", tint = if (composer.isBlank()) JestyColors.Muted else JestyColors.Accent)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun MessageBubble(viewModel: JestyViewModel, message: ChatMessage, isOwn: Boolean) {
    val scope = rememberCoroutineScope()
    var busy by remember { mutableStateOf(false) }
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = if (isOwn) Arrangement.End else Arrangement.Start,
    ) {
        Column(
            modifier = Modifier
                .clip(RoundedCornerShape(14.dp))
                .background(if (isOwn) JestyColors.Accent.copy(alpha = 0.22f) else JestyColors.Surface)
                .padding(10.dp),
        ) {
            when (message.kind) {
                "song" -> {
                    val song = message.song
                    if (song != null) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Artwork(song, viewModel, 42.dp)
                            Spacer(Modifier.width(8.dp))
                            Column(Modifier.weight(1f, fill = false)) {
                                Text(song.title, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Text(song.artist ?: "Unknown artist", color = JestyColors.Secondary, fontSize = 11.sp, maxLines = 1)
                            }
                            IconButton(onClick = { viewModel.player.play(song, listOf(song), 0) }) {
                                Icon(Icons.Default.PlayArrow, "Play", tint = JestyColors.Accent)
                            }
                        }
                    }
                }
                "playlist" -> {
                    Text(
                        "Playlist · ${message.playlistName ?: "Shared playlist"}${message.playlistSongCount?.let { " ($it songs)" } ?: ""}",
                        color = JestyColors.Text,
                        fontWeight = FontWeight.SemiBold,
                        fontSize = 13.sp,
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        PillButton(
                            text = "Play",
                            enabled = !busy,
                            onClick = {
                                busy = true
                                scope.launch {
                                    try {
                                        val details = viewModel.fetchMessagePlaylist(message.id)
                                        val first = details.songs.firstOrNull()
                                        if (first != null) viewModel.player.play(first, details.songs, 0)
                                    } catch (failure: Exception) {
                                        viewModel.socialError = failure.message ?: "Could not open that playlist."
                                    } finally {
                                        busy = false
                                    }
                                }
                            },
                        )
                        PillButton(
                            text = "Add to library",
                            secondary = true,
                            enabled = !busy,
                            onClick = {
                                busy = true
                                scope.launch {
                                    try {
                                        val copy = viewModel.copyMessagePlaylist(message.id)
                                        viewModel.socialNotice = "Added ${copy.name}."
                                        viewModel.refreshLibrary()
                                    } catch (failure: Exception) {
                                        viewModel.socialError = failure.message ?: "Could not copy that playlist."
                                    } finally {
                                        busy = false
                                    }
                                }
                            },
                        )
                    }
                }
                "artist" -> Text("🎤 ${message.artist ?: "Artist"}", color = JestyColors.Text, fontSize = 13.sp)
                "album" -> Text("💿 ${message.album ?: "Album"}", color = JestyColors.Text, fontSize = 13.sp)
                else -> Text(message.text ?: "", color = JestyColors.Text, fontSize = 14.sp)
            }
            if (!message.text.isNullOrBlank() && message.kind != "text") {
                Text(message.text ?: "", color = JestyColors.Secondary, fontSize = 12.sp, modifier = Modifier.padding(top = 4.dp))
            }
        }
    }
}

/// Pick friends and send a song or a playlist card with an optional note.
@Composable
fun SendCardDialog(
    viewModel: JestyViewModel,
    kind: String,
    title: String,
    subtitle: String,
    songId: String? = null,
    playlistId: String? = null,
    artist: String? = null,
    album: String? = null,
    albumArtist: String? = null,
    albumCoverUrl: String? = null,
    albumUrl: String? = null,
    onDismiss: () -> Unit,
) {
    var query by remember { mutableStateOf("") }
    var results by remember { mutableStateOf<List<UserSearchResult>>(emptyList()) }
    var selected by remember { mutableStateOf(setOf<String>()) }
    var note by remember { mutableStateOf("") }
    var sending by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    val selfId = viewModel.tokens?.userId
    val candidates = if (query.trim().length < 2) {
        viewModel.friends.filter { it.userId != selfId }.map {
            UserSearchResult(it.userId, it.username, it.role, it.hasAvatar, it.isOnline)
        }
    } else {
        results
    }

    LaunchedEffect(Unit) {
        if (viewModel.friends.isEmpty()) viewModel.loadFriends()
    }
    LaunchedEffect(query) {
        if (query.trim().length >= 2) {
            results = try {
                viewModel.searchUsers(query)
            } catch (_: Exception) {
                emptyList()
            }
        }
    }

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
                        Text("Send to a friend", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                        Text(title, color = JestyColors.Secondary, fontSize = 12.sp)
                    }
                }
                Text(subtitle, color = JestyColors.Secondary, fontSize = 12.sp, modifier = Modifier.padding(vertical = 4.dp))
                OutlinedTextField(
                    value = query,
                    onValueChange = { query = it },
                    modifier = Modifier.fillMaxWidth().padding(vertical = 8.dp),
                    placeholder = { Text("Search accounts") },
                    singleLine = true,
                )
                ErrorNote(viewModel.socialError)
                if (candidates.isEmpty()) {
                    Text("No account matches that name.", color = JestyColors.Muted, fontSize = 12.sp)
                }
                candidates.forEach { user ->
                    val checked = user.userId in selected
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable {
                                selected = if (checked) selected - user.userId else selected + user.userId
                            }
                            .padding(vertical = 4.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Checkbox(
                            checked = checked,
                            onCheckedChange = { value ->
                                selected = if (value) selected + user.userId else selected - user.userId
                            },
                        )
                        Text(user.username, color = JestyColors.Text, fontSize = 14.sp, modifier = Modifier.weight(1f))
                        if (user.isOnline) Text("Online", color = JestyColors.Success, fontSize = 11.sp)
                    }
                }
                OutlinedTextField(
                    value = note,
                    onValueChange = { note = it },
                    modifier = Modifier.fillMaxWidth().padding(vertical = 8.dp),
                    label = { Text("Add a note (optional)") },
                    maxLines = 3,
                )
                PillButton(
                    text = if (sending) "Sending…" else if (selected.size > 1) "Send to ${selected.size}" else "Send",
                    onClick = {
                        sending = true
                        viewModel.sendCardToFriends(
                            recipientIds = selected.toList(),
                            kind = kind,
                            songId = songId,
                            playlistId = playlistId,
                            artist = artist,
                            album = album,
                            albumArtist = albumArtist,
                            albumCoverUrl = albumCoverUrl,
                            albumUrl = albumUrl,
                            note = note,
                        ) { ok ->
                            sending = false
                            if (ok) onDismiss()
                        }
                    },
                    enabled = selected.isNotEmpty() && !sending,
                    icon = Icons.Default.Send,
                )
            }
        }
    }
}

@Composable
fun SharedPlaylistsSection(viewModel: JestyViewModel) {
    var opened by remember { mutableStateOf<SharedPlaylistInfo?>(null) }
    LaunchedEffect(Unit) { viewModel.loadSharedPlaylists() }
    if (viewModel.sharedPlaylists.isEmpty()) return
    Column(Modifier.fillMaxWidth()) {
        SectionTitle("From your synced server")
        viewModel.sharedPlaylists.forEach { item ->
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .clickable { opened = item }
                    .padding(horizontal = 16.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(
                    modifier = Modifier
                        .size(44.dp)
                        .clip(RoundedCornerShape(10.dp))
                        .background(JestyColors.SurfaceElevated),
                    contentAlignment = Alignment.Center,
                ) {
                    Text("♪", color = JestyColors.Accent, fontWeight = FontWeight.Bold)
                }
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(item.name, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(
                        "${item.peerName} · ${item.availableSongCount} of ${item.songCount} songs",
                        color = JestyColors.Secondary,
                        fontSize = 12.sp,
                        maxLines = 1,
                    )
                }
                if (item.imported) {
                    Text("Added", color = JestyColors.Accent, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                } else if (item.dismissed) {
                    Text("Not for me", color = JestyColors.Muted, fontSize = 11.sp)
                }
            }
        }
    }
    opened?.let { info ->
        SharedPlaylistDialog(viewModel, info) { opened = null }
    }
}

@Composable
private fun SharedPlaylistDialog(
    viewModel: JestyViewModel,
    info: SharedPlaylistInfo,
    onDismiss: () -> Unit,
) {
    var details by remember(info.id) { mutableStateOf<SharedPlaylistDetails?>(null) }
    var loading by remember(info.id) { mutableStateOf(true) }
    var error by remember(info.id) { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()

    fun reload() {
        scope.launch {
            loading = true
            try {
                details = viewModel.fetchSharedPlaylistDetails(info.id)
                error = null
            } catch (failure: Exception) {
                error = failure.message ?: "Could not load this playlist."
            } finally {
                loading = false
            }
        }
    }
    LaunchedEffect(info.id) { reload() }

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
                        Text(info.name, color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                        Text(
                            "${info.peerName} · ${details?.availableSongCount ?: info.availableSongCount} of ${details?.songCount ?: info.songCount} songs available",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                        )
                    }
                }
                ErrorNote(error)
                ErrorNote(viewModel.socialError)
                val imported = details?.imported ?: info.imported
                val dismissed = details?.dismissed ?: info.dismissed
                Row(
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    if (imported) {
                        Text("Already in your playlists.", color = JestyColors.Secondary, fontSize = 13.sp)
                    } else {
                        PillButton(
                            text = "Add to my library",
                            icon = Icons.Default.Add,
                            enabled = (details?.availableSongCount ?: info.availableSongCount) > 0,
                            onClick = {
                                viewModel.importSharedPlaylist(info.id) { ok -> if (ok) onDismiss() }
                            },
                        )
                        if (dismissed) {
                            PillButton(
                                text = "Restore",
                                secondary = true,
                                onClick = {
                                    viewModel.dismissSharedPlaylist(info.id, false)
                                    onDismiss()
                                },
                            )
                        } else {
                            PillButton(
                                text = "Not for me",
                                secondary = true,
                                onClick = {
                                    viewModel.dismissSharedPlaylist(info.id, true)
                                    onDismiss()
                                },
                            )
                        }
                    }
                }
                if (loading && details == null) {
                    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                        CircularProgressIndicator(color = JestyColors.Accent)
                    }
                } else {
                    LazyColumn(Modifier.fillMaxSize()) {
                        itemsIndexed(details?.songs.orEmpty(), key = { index, track -> "$index-${track.songId}-${track.title}-${track.album}" }) { _, track ->
                            Row(
                                modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 6.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(Modifier.weight(1f)) {
                                    Text(track.title, color = JestyColors.Text, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                    Text(
                                        listOfNotNull(track.artist, track.album).joinToString(" · "),
                                        color = JestyColors.Secondary,
                                        fontSize = 11.sp,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                }
                                if (!track.available) {
                                    Text("Not available", color = JestyColors.Muted, fontSize = 11.sp)
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
fun ReleasesDialog(viewModel: JestyViewModel, onDismiss: () -> Unit) {
    val context = LocalContext.current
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
                        Text("New releases", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                        Text("Albums by artists you listen to", color = JestyColors.Secondary, fontSize = 12.sp)
                    }
                }
                if (viewModel.releases.isEmpty()) {
                    Text(
                        "No new releases from the artists on your history yet.",
                        color = JestyColors.Secondary,
                        fontSize = 13.sp,
                        modifier = Modifier.padding(16.dp),
                    )
                } else {
                    LazyColumn(Modifier.fillMaxSize()) {
                        itemsIndexed(viewModel.releases, key = { index, release -> "$index-${release.artist}|${release.album}" }) { _, release ->
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .clickable(enabled = !release.url.isNullOrBlank()) {
                                        release.url?.let { url ->
                                            try {
                                                context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
                                            } catch (_: Exception) {
                                            }
                                        }
                                    }
                                    .padding(horizontal = 16.dp, vertical = 8.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(48.dp)
                                        .clip(RoundedCornerShape(8.dp))
                                        .background(JestyColors.SurfaceElevated),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    if (!release.coverUrl.isNullOrBlank()) {
                                        AsyncImage(
                                            model = release.coverUrl,
                                            contentDescription = release.album,
                                            contentScale = ContentScale.Crop,
                                            modifier = Modifier.fillMaxSize(),
                                        )
                                    } else {
                                        Text("♪", color = JestyColors.Muted)
                                    }
                                }
                                Spacer(Modifier.width(10.dp))
                                Column(Modifier.weight(1f)) {
                                    Text(release.album, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                    Text(
                                        listOfNotNull(release.artist, release.recordType, release.releaseDate).joinToString(" · "),
                                        color = JestyColors.Secondary,
                                        fontSize = 12.sp,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
fun PartyDialog(viewModel: JestyViewModel, onDismiss: () -> Unit) {
    var code by remember { mutableStateOf("") }
    val party = viewModel.party
    val state = party.state
    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Surface(Modifier.fillMaxSize(), color = JestyColors.Background) {
            Column(
                modifier = Modifier
                    .fillMaxSize()
                    .verticalScroll(rememberScrollState())
                    .padding(16.dp),
            ) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.Close, "Close", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text("Listening party", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                        Text(
                            if (state == null) "Two or more people, one queue, the same moment."
                            else if (party.isHost) "You choose the music; everyone follows your player."
                            else "Following ${state.hostUsername}.",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                        )
                    }
                }
                Spacer(Modifier.height(12.dp))
                ErrorNote(party.errorMessage)
                NoticeNote(party.notice)
                ErrorNote(viewModel.actionError)
                if (state == null) {
                    CardBox {
                        Text("Host a party", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 16.sp)
                        Text(
                            "You pick the songs. Friends join with a code and follow your player.",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                        )
                        Spacer(Modifier.height(8.dp))
                        PillButton(
                            text = if (party.busy) "Starting…" else "Start a party",
                            icon = Icons.Default.Add,
                            enabled = !party.busy,
                            onClick = { party.host() },
                        )
                    }
                    Spacer(Modifier.height(14.dp))
                    CardBox {
                        Text("Join a party", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 16.sp)
                        Text("Enter the code a friend shared with you.", color = JestyColors.Secondary, fontSize = 12.sp)
                        Spacer(Modifier.height(8.dp))
                        OutlinedTextField(
                            value = code,
                            onValueChange = { value ->
                                code = value.uppercase().filter { it.isLetterOrDigit() }.take(12)
                            },
                            modifier = Modifier.fillMaxWidth(),
                            label = { Text("Party code") },
                            singleLine = true,
                        )
                        Spacer(Modifier.height(8.dp))
                        PillButton(
                            text = "Join party",
                            secondary = true,
                            enabled = code.length >= 4 && !party.busy,
                            onClick = { party.join(code) },
                        )
                    }
                } else {
                    CardBox {
                        Text("PARTY CODE", color = JestyColors.Muted, fontSize = 10.sp, fontWeight = FontWeight.SemiBold)
                        Text(state.code, color = JestyColors.Text, fontSize = 30.sp, fontWeight = FontWeight.Bold)
                        Text(
                            "${state.members.size} in the party",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                        )
                    }
                    Spacer(Modifier.height(14.dp))
                    SectionTitle("In the party")
                    state.members.forEach { member ->
                        Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 4.dp)) {
                            Text(
                                member.username + if (member.isHost) " (host)" else "",
                                color = JestyColors.Text,
                                fontSize = 13.sp,
                                modifier = Modifier.weight(1f),
                            )
                        }
                    }
                    if (state.requests.isNotEmpty()) {
                        SectionTitle("Song requests")
                        state.requests.forEach { request ->
                            Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 4.dp)) {
                                Text(
                                    "${request.requestedByUsername} asked for a song (${request.mode})",
                                    color = JestyColors.Secondary,
                                    fontSize = 12.sp,
                                )
                            }
                        }
                    }
                    Spacer(Modifier.height(16.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        PillButton("Close", onClick = onDismiss, secondary = true)
                        PillButton(
                            text = if (party.isHost) "End party" else "Leave party",
                            enabled = !party.busy,
                            onClick = { party.leave() },
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun CardBox(content: @Composable () -> Unit) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(14.dp))
            .background(JestyColors.Surface)
            .padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        content()
    }
}
