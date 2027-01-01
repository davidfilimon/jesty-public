package com.jesty.android

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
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
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage
import coil.request.ImageRequest
import kotlin.math.roundToInt

private fun formatBytes(bytes: Long): String {
    if (bytes < 1024) return "$bytes B"
    val kb = bytes / 1024.0
    if (kb < 1024) return "%.1f KB".format(kb)
    val mb = kb / 1024.0
    if (mb < 1024) return "%.1f MB".format(mb)
    return "%.2f GB".format(mb / 1024.0)
}

@Composable
fun ProfileSectionBlock(
    title: String,
    content: @Composable ColumnScope.() -> Unit,
) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .padding(horizontal = 20.dp, vertical = 18.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text(
            text = title,
            color = JestyColors.Text,
            fontSize = 15.sp,
            fontWeight = FontWeight.SemiBold,
        )
        content()
    }
    HorizontalDivider(
        color = JestyColors.Line,
        modifier = Modifier.padding(horizontal = 20.dp),
    )
}

@Composable
fun ProfileKeyValueRow(label: String, value: String) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(label, color = JestyColors.Secondary, fontSize = 13.sp, modifier = Modifier.weight(1f))
        Text(value, color = JestyColors.Text, fontSize = 13.sp, fontWeight = FontWeight.Medium, maxLines = 1)
    }
}

@Composable
fun DownloadsSection(viewModel: JestyViewModel) {
    val offline = viewModel.offline
    val records = offline.playlists
    ProfileSectionBlock("Offline downloads") {
        Text(
            if (records.isEmpty()) "No playlists downloaded on this device."
            else "${records.size} downloaded playlist${if (records.size == 1) "" else "s"} · ${formatBytes(offline.usageBytes)}",
            color = JestyColors.Secondary,
            fontSize = 13.sp,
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
        records.forEachIndexed { index, record ->
            if (index > 0) HorizontalDivider(color = JestyColors.Line)
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(vertical = 4.dp),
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

@Composable
private fun PasswordField(
    label: String,
    value: String,
    onValueChange: (String) -> Unit,
    placeholder: String,
    enabled: Boolean,
    show: Boolean,
    onToggleShow: () -> Unit,
) {
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Text(
            text = label,
            color = JestyColors.Secondary,
            fontSize = 12.sp,
            fontWeight = FontWeight.Medium,
        )
        OutlinedTextField(
            value = value,
            onValueChange = onValueChange,
            enabled = enabled,
            placeholder = { Text(placeholder, color = JestyColors.Muted) },
            modifier = Modifier.fillMaxWidth(),
            singleLine = true,
            shape = RoundedCornerShape(8.dp),
            colors = OutlinedTextFieldDefaults.colors(
                focusedContainerColor = JestyColors.Background,
                unfocusedContainerColor = JestyColors.Surface,
                disabledContainerColor = JestyColors.Surface,
                focusedBorderColor = JestyColors.Accent,
                unfocusedBorderColor = JestyColors.Line,
                disabledBorderColor = JestyColors.Line,
                focusedTextColor = JestyColors.Text,
                unfocusedTextColor = JestyColors.Text,
                disabledTextColor = JestyColors.Secondary,
                cursorColor = JestyColors.Accent,
            ),
            visualTransformation = if (show) VisualTransformation.None else PasswordVisualTransformation(),
            trailingIcon = {
                IconButton(onClick = onToggleShow) {
                    Icon(
                        imageVector = if (show) Icons.Default.VisibilityOff else Icons.Default.Visibility,
                        contentDescription = if (show) "Hide password" else "Show password",
                        tint = JestyColors.Secondary,
                    )
                }
            },
        )
    }
}

@Composable
fun ChangePasswordSection(viewModel: JestyViewModel) {
    var currentPassword by remember { mutableStateOf("") }
    var newPassword by remember { mutableStateOf("") }
    var confirmPassword by remember { mutableStateOf("") }
    var showCurrent by remember { mutableStateOf(false) }
    var showNew by remember { mutableStateOf(false) }
    var showConfirm by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    var notice by remember { mutableStateOf<String?>(null) }
    val editable = !busy
    val ready = currentPassword.isNotEmpty() && newPassword.length >= 12 && confirmPassword.isNotEmpty()

    ProfileSectionBlock("Change password") {
        Text(
            "Your other signed-in devices will be logged out.",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        PasswordField(
            label = "Current password",
            value = currentPassword,
            onValueChange = {
                currentPassword = it
                error = null
                notice = null
            },
            placeholder = "Your current password",
            enabled = editable,
            show = showCurrent,
            onToggleShow = { showCurrent = !showCurrent },
        )
        PasswordField(
            label = "New password",
            value = newPassword,
            onValueChange = {
                newPassword = it
                error = null
                notice = null
            },
            placeholder = "At least 12 characters",
            enabled = editable,
            show = showNew,
            onToggleShow = { showNew = !showNew },
        )
        PasswordField(
            label = "Confirm new password",
            value = confirmPassword,
            onValueChange = {
                confirmPassword = it
                error = null
                notice = null
            },
            placeholder = "Repeat the new password",
            enabled = editable,
            show = showConfirm,
            onToggleShow = { showConfirm = !showConfirm },
        )
        ErrorNote(error)
        NoticeNote(notice)
        PillButton(
            text = if (busy) "Updating…" else "Update password",
            enabled = ready && !busy,
            onClick = {
                error = null
                notice = null
                if (newPassword != confirmPassword) {
                    error = "The new passwords do not match."
                } else {
                    busy = true
                    viewModel.changePassword(currentPassword, newPassword) { failure ->
                        busy = false
                        if (failure != null) {
                            error = failure
                        } else {
                            currentPassword = ""
                            newPassword = ""
                            confirmPassword = ""
                            notice = "Password updated. Your other signed-in devices have been signed out."
                        }
                    }
                }
            },
        )
    }
}

@Composable
fun DevicesSection(viewModel: JestyViewModel) {
    LaunchedEffect(Unit) { viewModel.refreshDevices() }
    val response = viewModel.devices
    ProfileSectionBlock("Playback devices") {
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
        devices.forEachIndexed { index, device ->
            if (index > 0) HorizontalDivider(color = JestyColors.Line)
            val isCurrent = device.clientId == currentId
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(vertical = 4.dp),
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

@Composable
fun SessionsSection(viewModel: JestyViewModel) {
    LaunchedEffect(Unit) { viewModel.loadSessions() }
    ProfileSectionBlock("Signed-in devices") {
        Text(
            "Devices using your account. Sign out one you no longer use or lost.",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        if (viewModel.sessions.isEmpty()) {
            Text("No active sessions.", color = JestyColors.Muted, fontSize = 12.sp)
        }
        viewModel.sessions.forEachIndexed { index, session ->
            if (index > 0) HorizontalDivider(color = JestyColors.Line)
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(vertical = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(Modifier.weight(1f)) {
                    Text(
                        (session.deviceName?.takeIf { it.isNotBlank() } ?: "Unknown device") +
                            if (session.current) " (this device)" else "",
                        color = JestyColors.Text,
                        fontWeight = FontWeight.SemiBold,
                        fontSize = 13.sp,
                    )
                    Text(
                        session.lastSeenAt.take(16).replace('T', ' '),
                        color = JestyColors.Muted,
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

@Composable
fun ScrobblingSection(viewModel: JestyViewModel) {
    var token by remember { mutableStateOf("") }
    LaunchedEffect(Unit) { viewModel.loadScrobbling() }
    ProfileSectionBlock("ListenBrainz") {
        if (viewModel.scrobblingConnected) {
            Text("Scrobbling is on. Completed plays are sent to ListenBrainz.", color = JestyColors.Success, fontSize = 13.sp, fontWeight = FontWeight.Medium)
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
                placeholder = { Text("Paste your ListenBrainz token", color = JestyColors.Muted) },
                singleLine = true,
                shape = RoundedCornerShape(8.dp),
                colors = OutlinedTextFieldDefaults.colors(
                    focusedContainerColor = JestyColors.Background,
                    unfocusedContainerColor = JestyColors.Surface,
                    focusedBorderColor = JestyColors.Accent,
                    unfocusedBorderColor = JestyColors.Line,
                ),
            )
            PillButton(
                text = "Connect",
                enabled = token.isNotBlank(),
                onClick = { viewModel.updateScrobbling(token) },
            )
        }
    }
}

@Composable
fun RadioDjSection(viewModel: JestyViewModel) {
    LaunchedEffect(Unit) { viewModel.loadRadioDjStatus() }
    val status = viewModel.radioDjStatus
    val available = status?.isAvailable == true
    ProfileSectionBlock("Radio DJ") {
        Text(
            "Optional spoken host that drops in between tracks to talk about your music and what is coming next.",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(
                    "Enable Radio DJ",
                    color = if (available) JestyColors.Text else JestyColors.Muted,
                    fontSize = 14.sp,
                )
                Text(
                    text = when {
                        status == null && viewModel.radioDjStatusLoading -> "Checking the server…"
                        status == null -> "Could not read the Radio DJ status."
                        !status.enabled -> "Radio DJ is not enabled on this server."
                        !status.ttsConfigured -> "No voice engine is configured on the server."
                        !status.isAvailable -> "The voice server is not reachable right now."
                        else -> status.stationName.ifBlank { "Radio DJ" } + " is ready."
                    },
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                )
            }
            Switch(
                checked = available && viewModel.radioDjEnabled,
                enabled = available,
                onCheckedChange = {
                    viewModel.updateRadioDjEnabled(it)
                    if (!it) viewModel.stopRadioDjPreview()
                },
                colors = SwitchDefaults.colors(
                    checkedThumbColor = Color.White,
                    checkedTrackColor = JestyColors.Accent,
                ),
            )
        }
        if (status == null && !viewModel.radioDjStatusLoading) {
            ErrorNote(viewModel.radioDjStatusError)
        }
        if (available && viewModel.radioDjEnabled) {
            Spacer(Modifier.height(4.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text("Frequency", color = JestyColors.Text, fontSize = 14.sp)
                Text(
                    text = if (viewModel.radioDjEverySongs <= 1) {
                        "After every song"
                    } else {
                        "Every ${viewModel.radioDjEverySongs} songs"
                    },
                    color = JestyColors.Secondary,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.SemiBold,
                )
            }
            Slider(
                value = (16 - viewModel.radioDjEverySongs).toFloat(),
                onValueChange = {
                    viewModel.updateRadioDjEverySongs((16 - it.roundToInt()).coerceIn(1, 15))
                },
                valueRange = 1f..15f,
                steps = 13,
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
                Text("Every 15 songs", color = JestyColors.Muted, fontSize = 11.sp)
                Text("After every song", color = JestyColors.Muted, fontSize = 11.sp)
            }
        }
        if (available && viewModel.radioDjEnabled) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                PillButton(
                    text = when {
                        viewModel.radioDjPreviewBusy -> "Loading voice…"
                        viewModel.radioDjPreviewPlaying -> "Stop preview"
                        else -> "Preview voice"
                    },
                    secondary = true,
                    enabled = !viewModel.radioDjPreviewBusy,
                    onClick = {
                        if (viewModel.radioDjPreviewPlaying) {
                            viewModel.stopRadioDjPreview()
                        } else {
                            viewModel.previewRadioDj()
                        }
                    },
                )
                viewModel.radioDjPreviewVoiceLabel?.let { label ->
                    Text(label, color = JestyColors.Secondary, fontSize = 12.sp)
                }
            }
            viewModel.radioDjPreviewScript?.let { script ->
                Text("“$script”", color = JestyColors.Secondary, fontSize = 12.sp)
            }
            ErrorNote(viewModel.radioDjPreviewError)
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
    ProfileSectionBlock("Server update") {
        val status = viewModel.serverUpdateStatus
        val detail = when {
            status == null -> "Check whether the server has a newer build."
            status.reason != null -> status.reason ?: ""
            status.available -> "Update available: ${status.latestRevision ?: "a newer build"}${status.branch?.let { " on $it" } ?: ""}."
            status.currentRevision != null -> "Running ${status.branch?.let { "$it at " } ?: ""}${status.currentRevision}."
            else -> ""
        }
        Text(detail, color = JestyColors.Secondary, fontSize = 13.sp)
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

    val info = viewModel.serverConnectInfo
    ProfileSectionBlock("Connect a phone") {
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
                        .size(200.dp)
                        .clip(RoundedCornerShape(8.dp))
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
