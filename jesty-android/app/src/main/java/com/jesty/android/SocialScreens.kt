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
import androidx.compose.foundation.layout.offset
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
import androidx.compose.material.icons.filled.ChevronRight
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Forum
import androidx.compose.material.icons.filled.People
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Send
import androidx.compose.material.icons.filled.WifiOff
import androidx.compose.material.icons.outlined.AccountCircle
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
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
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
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
fun FriendsScreen(viewModel: JestyViewModel, onOpenProfile: () -> Unit = {}) {
    var refreshing by remember { mutableStateOf(false) }
    val refreshScope = rememberCoroutineScope()
    var showMessages by remember { mutableStateOf(false) }
    var selectedPerson by remember { mutableStateOf<MessagePerson?>(null) }
    var selectedProfile by remember { mutableStateOf<ActivityUser?>(null) }
    val selfId = viewModel.tokens?.userId

    LaunchedEffect(Unit) {
        if (viewModel.accountProfile == null) viewModel.loadAccountProfile()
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
            val listenerCount = viewModel.friends.size
            JestyTopBar(
                title = "Friends",
                subtitle = if (listenerCount == 1) "1 listener online" else "$listenerCount listeners online",
                actions = {
                    Box {
                        CircleIconButton(
                            icon = Icons.Default.Forum,
                            contentDescription = "Messages",
                            onClick = { showMessages = true },
                        )
                        if (viewModel.unreadMessages > 0) {
                            Text(
                                text = if (viewModel.unreadMessages > 99) "99+" else viewModel.unreadMessages.toString(),
                                color = Color.White,
                                fontSize = 10.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier
                                    .align(Alignment.TopEnd)
                                    .offset(x = 4.dp, y = (-4).dp)
                                    .clip(RoundedCornerShape(50))
                                    .background(JestyColors.Accent)
                                    .padding(horizontal = 5.dp, vertical = 1.dp),
                            )
                        }
                    }
                    Spacer(Modifier.width(8.dp))
                    CircleIconButton(
                        icon = Icons.Default.Refresh,
                        contentDescription = "Refresh",
                        onClick = { viewModel.loadFriends() },
                    )
                    Spacer(Modifier.width(8.dp))
                    UserAvatar(
                        viewModel = viewModel,
                        userId = selfId,
                        hasAvatar = viewModel.accountProfile?.hasAvatar == true,
                        size = 36.dp,
                        contentDescription = "Open profile",
                        modifier = Modifier.clickable(onClick = onOpenProfile),
                    )
                },
            )
            if (!viewModel.friendsError.isNullOrBlank() && viewModel.friends.isNotEmpty()) {
                ErrorNote(viewModel.friendsError)
            }
            ErrorNote(viewModel.socialError)
            NoticeNote(viewModel.socialNotice)
            if (viewModel.friendsLoading && viewModel.friends.isEmpty()) {
                Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                    CircularProgressIndicator(color = JestyColors.Accent)
                }
            } else if (viewModel.friends.isEmpty()) {
                if (!viewModel.friendsError.isNullOrBlank()) {
                    FriendsEmptyState(
                        icon = Icons.Default.WifiOff,
                        title = "Could not load your friends",
                        message = viewModel.friendsError ?: "",
                    )
                } else {
                    FriendsEmptyState(
                        icon = Icons.Default.People,
                        title = "Nobody else is online",
                        message = "When you open Jesty on another device, everyone listening shows up here.",
                    )
                }
            } else {
                LazyColumn(Modifier.fillMaxSize()) {
                    items(viewModel.friends, key = { it.userId }) { user ->
                        val unread = viewModel.messageThreads.firstOrNull { it.person.userId == user.userId }?.unreadCount ?: 0
                        val isSelf = user.userId == selfId
                        val listening = user.songTitle != null
                        val statusText = when {
                            !listening -> "Idle"
                            user.songArtist.isNullOrEmpty() -> user.songTitle ?: "Idle"
                            else -> "${user.songTitle} · ${user.songArtist}"
                        }
                        Column(Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(horizontal = 16.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Row(
                                    modifier = Modifier
                                        .weight(1f)
                                        .clickable {
                                            if (isSelf) {
                                                selectedProfile = user
                                            } else {
                                                selectedPerson = MessagePerson(
                                                    userId = user.userId,
                                                    username = user.username,
                                                    hasAvatar = user.hasAvatar,
                                                    isOnline = listening,
                                                )
                                            }
                                        }
                                        .padding(vertical = 9.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    UserAvatar(
                                        viewModel = viewModel,
                                        userId = user.userId,
                                        hasAvatar = user.hasAvatar,
                                        size = 44.dp,
                                        isOnline = listening,
                                        contentDescription = user.username,
                                    )
                                    Spacer(Modifier.width(12.dp))
                                    Column(Modifier.weight(1f)) {
                                        Row(verticalAlignment = Alignment.CenterVertically) {
                                            Text(
                                                text = user.username,
                                                color = JestyColors.Text,
                                                fontWeight = FontWeight.SemiBold,
                                                fontSize = 15.sp,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                                modifier = Modifier.weight(1f, fill = false),
                                            )
                                            if (isSelf) {
                                                Spacer(Modifier.width(6.dp))
                                                Text(
                                                    text = "You",
                                                    color = JestyColors.Secondary,
                                                    fontSize = 11.sp,
                                                    fontWeight = FontWeight.Bold,
                                                    modifier = Modifier
                                                        .clip(RoundedCornerShape(50))
                                                        .background(JestyColors.SurfaceElevated)
                                                        .padding(horizontal = 6.dp, vertical = 1.dp),
                                                )
                                            }
                                            if (unread > 0) {
                                                Spacer(Modifier.width(6.dp))
                                                Text(
                                                    text = unread.toString(),
                                                    color = Color.White,
                                                    fontSize = 11.sp,
                                                    fontWeight = FontWeight.Bold,
                                                    modifier = Modifier
                                                        .clip(RoundedCornerShape(50))
                                                        .background(JestyColors.Accent)
                                                        .padding(horizontal = 6.dp, vertical = 1.dp),
                                                )
                                            }
                                        }
                                        Spacer(Modifier.height(3.dp))
                                        Row(verticalAlignment = Alignment.CenterVertically) {
                                            Box(
                                                modifier = Modifier
                                                    .size(6.dp)
                                                    .clip(CircleShape)
                                                    .background(if (listening) JestyColors.Accent else JestyColors.Muted),
                                            )
                                            Spacer(Modifier.width(6.dp))
                                            Text(
                                                text = statusText,
                                                color = if (listening) JestyColors.Secondary else JestyColors.Muted,
                                                fontSize = 12.sp,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                        }
                                    }
                                    Spacer(Modifier.width(8.dp))
                                    Icon(
                                        Icons.Default.ChevronRight,
                                        contentDescription = null,
                                        tint = JestyColors.Muted,
                                        modifier = Modifier.size(14.dp),
                                    )
                                }
                                if (!isSelf) {
                                    Box(
                                        modifier = Modifier
                                            .size(width = 34.dp, height = 44.dp)
                                            .clickable { selectedProfile = user },
                                        contentAlignment = Alignment.Center,
                                    ) {
                                        Icon(
                                            Icons.Outlined.AccountCircle,
                                            contentDescription = "View ${user.username}'s profile",
                                            tint = JestyColors.Secondary,
                                            modifier = Modifier.size(20.dp),
                                        )
                                    }
                                }
                            }
                            HorizontalDivider(
                                modifier = Modifier.padding(start = 72.dp),
                                thickness = 0.5.dp,
                                color = JestyColors.Line,
                            )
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
    selectedProfile?.let { user ->
        PublicProfileDialog(
            viewModel = viewModel,
            userId = user.userId,
            username = user.username,
            role = user.role,
            hasAvatar = user.hasAvatar,
            isOnline = user.songTitle != null,
        ) { selectedProfile = null }
    }
}

@Composable
private fun FriendsEmptyState(icon: ImageVector, title: String, message: String) {
    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 28.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.Center,
    ) {
        Icon(icon, contentDescription = null, tint = JestyColors.Muted, modifier = Modifier.size(34.dp))
        Spacer(Modifier.height(10.dp))
        Text(title, color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 16.sp)
        Spacer(Modifier.height(4.dp))
        Text(message, color = JestyColors.Secondary, fontSize = 12.sp, textAlign = TextAlign.Center)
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
                                UserAvatar(
                                    viewModel = viewModel,
                                    userId = thread.person.userId,
                                    hasAvatar = thread.person.hasAvatar,
                                    size = 46.dp,
                                    isOnline = thread.person.isOnline,
                                    contentDescription = thread.person.username,
                                )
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
    // Messages arrive live while the chat is open instead of only after sending.
    LaunchedEffect(person.userId) {
        while (isActive) {
            delay(5_000)
            try {
                val fresh = viewModel.fetchConversation(person.userId)
                if (fresh != messages) messages = fresh
                error = null
            } catch (_: Exception) {
                // A failed poll keeps the messages already on screen.
            }
        }
    }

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
                        UserAvatar(
                            viewModel = viewModel,
                            userId = user.userId,
                            hasAvatar = user.hasAvatar,
                            size = 34.dp,
                            isOnline = user.isOnline,
                            contentDescription = user.username,
                        )
                        Spacer(Modifier.width(8.dp))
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
    val items = viewModel.sharedPlaylists.filter { !it.dismissed && !it.imported }
    if (items.isEmpty()) return
    Column(Modifier.fillMaxWidth()) {
        SectionTitle("From your synced server")
        items.forEach { item ->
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
                                    .clickable(enabled = isWebUrl(release.url)) {
                                        release.url?.takeIf { isWebUrl(it) }?.let { url ->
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
                    if (party.isHost) {
                        Spacer(Modifier.height(10.dp))
                        CardBox {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Column(Modifier.weight(1f)) {
                                    Text(
                                        "Play audio only on this device",
                                        color = JestyColors.Text,
                                        fontWeight = FontWeight.SemiBold,
                                        fontSize = 14.sp,
                                    )
                                    Text(
                                        "Guests keep controlling the queue and playback but stay silent, for example when this device drives a speaker.",
                                        color = JestyColors.Secondary,
                                        fontSize = 12.sp,
                                    )
                                }
                                Switch(
                                    checked = state.hostOnlyAudio,
                                    onCheckedChange = { party.setHostOnlyAudio(it) },
                                    colors = SwitchDefaults.colors(
                                        checkedThumbColor = Color.White,
                                        checkedTrackColor = JestyColors.Accent,
                                    ),
                                )
                            }
                        }
                    } else if (state.hostOnlyAudio) {
                        Spacer(Modifier.height(10.dp))
                        Text(
                            "Audio is playing only on ${state.hostUsername}'s device. You can still pause, skip and change the queue.",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                            modifier = Modifier.padding(horizontal = 4.dp),
                        )
                    }
                    if (state.requests.isNotEmpty()) {
                        SectionTitle("Song requests")
                        state.requests.forEach { request ->
                            Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 4.dp)) {
                                val title = party.songTitle(request.songId)
                                Text(
                                    if (title != null) {
                                        "${request.requestedByUsername} asked for \"$title\" (${request.mode})"
                                    } else {
                                        "${request.requestedByUsername} asked for a song (${request.mode})"
                                    },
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
