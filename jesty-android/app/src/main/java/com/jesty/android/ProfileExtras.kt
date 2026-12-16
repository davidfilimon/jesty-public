package com.jesty.android

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage
import coil.request.ImageRequest

private fun formatBytes(bytes: Long): String {
    if (bytes < 1024) return "$bytes B"
    val kb = bytes / 1024.0
    if (kb < 1024) return "%.1f KB".format(kb)
    val mb = kb / 1024.0
    if (mb < 1024) return "%.1f MB".format(mb)
    return "%.2f GB".format(mb / 1024.0)
}

@Composable
fun DownloadsSection(viewModel: JestyViewModel) {
    val offline = viewModel.offline
    val records = offline.playlists
    SectionTitle("Downloads")
    Card(
        modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
        colors = CardDefaults.cardColors(containerColor = JestyColors.Surface),
    ) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(
                if (records.isEmpty()) "No playlists downloaded on this device."
                else "${records.size} downloaded playlist${if (records.size == 1) "" else "s"} · ${formatBytes(offline.usageBytes)}",
                color = JestyColors.Text,
                fontWeight = FontWeight.SemiBold,
                fontSize = 14.sp,
            )
            val downloading = offline.downloadingPlaylistId
            if (downloading != null) {
                Text(
                    "Downloading ${offline.progressDone} of ${offline.progressTotal}…",
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                )
                val progress = if (offline.progressTotal > 0) {
                    offline.progressDone.toFloat() / offline.progressTotal
                } else 0f
                LinearProgressIndicator(
                    progress = { progress },
                    modifier = Modifier.fillMaxWidth(),
                    color = JestyColors.Accent,
                    trackColor = JestyColors.Line,
                )
            }
            ErrorNote(offline.errorMessage)
            records.forEach { record ->
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(Modifier.weight(1f)) {
                        Text(record.name, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 13.sp, maxLines = 1)
                        Text("${record.songs.size} songs", color = JestyColors.Secondary, fontSize = 11.sp)
                    }
                    PillButton(
                        text = "Remove",
                        secondary = true,
                        onClick = { viewModel.removeOfflinePlaylist(record.id) },
                    )
                }
            }
        }
    }
}

@Composable
fun DevicesSection(viewModel: JestyViewModel) {
    LaunchedEffect(Unit) { viewModel.refreshDevices() }
    val response = viewModel.devices
    SectionTitle("Playback devices")
    Card(
        modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
        colors = CardDefaults.cardColors(containerColor = JestyColors.Surface),
    ) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(
                "Playback follows one device at a time. Choose another signed-in device to move it there.",
                color = JestyColors.Secondary,
                fontSize = 12.sp,
            )
            ErrorNote(viewModel.actionError)
            NoticeNote(viewModel.actionNotice)
            val devices = response?.devices.orEmpty()
            if (devices.isEmpty()) {
                Text("No other devices are online right now.", color = JestyColors.Muted, fontSize = 12.sp)
            }
            val currentId = viewModel.currentClientId()
            devices.forEach { device ->
                val isCurrent = device.clientId == currentId
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(Modifier.weight(1f)) {
                        Text(
                            text = (device.name ?: "Unknown device") + if (isCurrent) " (this device)" else "",
                            color = JestyColors.Text,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 13.sp,
                            maxLines = 1,
                        )
                        val playing = device.songTitle ?: device.radioName
                        Text(
                            when {
                                device.isPlaying && playing != null -> "Playing $playing"
                                playing != null -> "Paused on $playing"
                                device.isPlaying -> "Playing"
                                else -> "Idle"
                            },
                            color = JestyColors.Secondary,
                            fontSize = 11.sp,
                            maxLines = 1,
                        )
                    }
                    if (!isCurrent && device.canTransfer) {
                        PillButton(
                            text = "Move here",
                            secondary = true,
                            onClick = { viewModel.transferPlaybackTo(device) },
                        )
                    } else if (isCurrent && response?.activeClientId == device.clientId) {
                        Text("Active", color = JestyColors.Success, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                    }
                }
            }
        }
    }
}

@Composable
fun SessionsSection(viewModel: JestyViewModel) {
    LaunchedEffect(Unit) { viewModel.loadSessions() }
    SectionTitle("Signed-in devices")
    Card(
        modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
        colors = CardDefaults.cardColors(containerColor = JestyColors.Surface),
    ) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(
                "Devices using your account. Sign out one you no longer use or lost.",
                color = JestyColors.Secondary,
                fontSize = 12.sp,
            )
            if (viewModel.sessions.isEmpty()) {
                Text("No active sessions.", color = JestyColors.Muted, fontSize = 12.sp)
            }
            viewModel.sessions.forEach { session ->
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(Modifier.weight(1f)) {
                        Text(
                            (session.deviceName?.takeIf { it.isNotBlank() } ?: "Unknown device") +
                                if (session.current) " (current)" else "",
                            color = JestyColors.Text,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 13.sp,
                        )
                        Text(
                            session.lastSeenAt.take(16).replace('T', ' '),
                            color = JestyColors.Secondary,
                            fontSize = 11.sp,
                        )
                    }
                    if (!session.current) {
                        PillButton(
                            text = "Sign out",
                            secondary = true,
                            onClick = { viewModel.revokeSession(session.id) },
                        )
                    }
                }
            }
        }
    }
}

@Composable
fun ScrobblingSection(viewModel: JestyViewModel) {
    var token by remember { mutableStateOf("") }
    LaunchedEffect(Unit) { viewModel.loadScrobbling() }
    SectionTitle("ListenBrainz")
    Card(
        modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
        colors = CardDefaults.cardColors(containerColor = JestyColors.Surface),
    ) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            if (viewModel.scrobblingConnected) {
                Text("ListenBrainz connected.", color = JestyColors.Success, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                PillButton(
                    text = "Disconnect",
                    secondary = true,
                    onClick = { viewModel.updateScrobbling("") },
                )
            } else {
                Text(
                    "Paste a ListenBrainz user token to scrobble your plays.",
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                )
                OutlinedTextField(
                    value = token,
                    onValueChange = { token = it },
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text("ListenBrainz token") },
                    singleLine = true,
                )
                PillButton(
                    text = "Connect",
                    enabled = token.isNotBlank(),
                    onClick = { viewModel.updateScrobbling(token) },
                )
            }
        }
    }
}

@Composable
fun AdminServerSections(viewModel: JestyViewModel) {
    if (viewModel.tokens?.role != "admin") return
    LaunchedEffect(Unit) {
        viewModel.loadServerUpdate()
        viewModel.loadServerConnect()
    }
    SectionTitle("Server update")
    Card(
        modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
        colors = CardDefaults.cardColors(containerColor = JestyColors.Surface),
    ) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            val status = viewModel.serverUpdateStatus
            val detail = when {
                status == null -> "Check whether the server has a newer build."
                status.reason != null -> status.reason ?: ""
                status.available -> "Update available: ${status.latestRevision ?: "a newer build"}${status.branch?.let { " on $it" } ?: ""}."
                status.currentRevision != null -> "Running ${status.branch?.let { "$it at " } ?: ""}${status.currentRevision}."
                else -> ""
            }
            Text(detail, color = JestyColors.Text, fontSize = 13.sp)
            if (status?.partyRunning == true) {
                Text("A listening party is running. Wait for it to end.", color = JestyColors.Secondary, fontSize = 12.sp)
            }
            val running = status?.updateRunning == true || viewModel.serverUpdateBusy
            when {
                running -> Text("Updating the server. It restarts on its own when ready.", color = JestyColors.Secondary, fontSize = 12.sp)
                status?.available == true -> PillButton(
                    text = "Update to ${status.latestRevision ?: "the latest build"}",
                    enabled = status.partyRunning != true,
                    onClick = { viewModel.startServerUpdate() },
                )
                else -> PillButton(
                    text = if (viewModel.serverUpdateChecking) "Checking…" else "Check for updates",
                    secondary = true,
                    enabled = !viewModel.serverUpdateChecking,
                    onClick = { viewModel.loadServerUpdate() },
                )
            }
            ErrorNote(viewModel.serverUpdateError)
            NoticeNote(viewModel.serverUpdateMessage)
        }
    }

    SectionTitle("Connect a phone")
    val info = viewModel.serverConnectInfo
    Card(
        modifier = Modifier.fillMaxWidth().padding(16.dp),
        colors = CardDefaults.cardColors(containerColor = JestyColors.Surface),
    ) {
        Column(
            modifier = Modifier.padding(16.dp).fillMaxWidth(),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            if (info == null) {
                Text("Loading the connection details…", color = JestyColors.Secondary, fontSize = 12.sp)
            } else {
                Text(info.url, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 13.sp)
                if (!info.inviteCode.isNullOrBlank()) {
                    Text("Invite code: ${info.inviteCode}", color = JestyColors.Secondary, fontSize = 12.sp)
                }
                val accessToken = viewModel.tokens?.accessToken
                if (accessToken != null) {
                    AsyncImage(
                        model = ImageRequest.Builder(LocalContext.current)
                            .data(viewModel.serverQrUrl())
                            .addHeader("Authorization", "Bearer $accessToken")
                            .crossfade(true)
                            .build(),
                        contentDescription = "Connect QR code",
                        contentScale = ContentScale.Fit,
                        modifier = Modifier
                            .size(220.dp)
                            .clip(RoundedCornerShape(12.dp))
                            .background(JestyColors.SurfaceElevated),
                    )
                }
                Text(
                    "Scan this code from another phone to point it at this server.",
                    color = JestyColors.Muted,
                    fontSize = 11.sp,
                )
            }
        }
    }
}
