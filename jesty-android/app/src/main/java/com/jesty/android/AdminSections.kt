package com.jesty.android

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay

private fun copyToClipboard(context: Context, label: String, text: String) {
    val manager = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
    manager.setPrimaryClip(ClipData.newPlainText(label, text))
    Toast.makeText(context, "Copied.", Toast.LENGTH_SHORT).show()
}

@Composable
fun AdminLibrarySections(viewModel: JestyViewModel) {
    val importer = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        viewModel.importSongs(uris)
    }
    ProfileSectionBlock("Import songs") {
        Text(
            "Upload audio files from this phone into the server's library. They land in the folder below and are scanned like any other track.",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        if (viewModel.importingSongs) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                LinearProgressIndicator(
                    modifier = Modifier.width(80.dp),
                    color = JestyColors.Accent,
                    trackColor = JestyColors.Line,
                )
                Text("Uploading songs…", color = JestyColors.Secondary, fontSize = 12.sp)
            }
        }
        NoticeNote(viewModel.importNotice)
        ErrorNote(viewModel.importError)
        if (viewModel.genreStatus?.running == true) {
            Text(
                "Library metadata is being filled in. Wait for it to finish, then import.",
                color = JestyColors.Secondary,
                fontSize = 12.sp,
            )
        }
        PillButton(
            text = if (viewModel.importingSongs) "Uploading…" else "Import songs",
            enabled = !viewModel.importingSongs && viewModel.genreStatus?.running != true,
            secondary = true,
            onClick = { importer.launch(arrayOf("audio/*")) },
        )
    }

    if (viewModel.tokens?.role != "admin") return

    LaunchedEffect(Unit) {
        viewModel.loadLibraryLocation()
        viewModel.loadGenreLookup()
        viewModel.loadAudioAnalysis()
    }
    LaunchedEffect(viewModel.genreStatus?.running) {
        while (viewModel.genreStatus?.running == true) {
            delay(1500)
            viewModel.loadGenreLookup()
        }
    }
    LaunchedEffect(viewModel.analysisStatus?.running) {
        while (viewModel.analysisStatus?.running == true) {
            delay(1500)
            viewModel.loadAudioAnalysis()
        }
    }

    var libraryPath by remember { mutableStateOf("") }
    val location = viewModel.libraryLocation
    LaunchedEffect(location?.path) {
        if (location != null && libraryPath.isBlank()) libraryPath = location.path
    }
    ProfileSectionBlock("Server library folder") {
        Text(
            "Where this server saves imported songs and playlists. This is not the folder used for downloads on this phone.",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        OutlinedTextField(
            value = libraryPath,
            onValueChange = { libraryPath = it },
            modifier = Modifier.fillMaxWidth(),
            placeholder = { Text(location?.defaultPath ?: "music", color = JestyColors.Muted) },
            singleLine = true,
            shape = RoundedCornerShape(8.dp),
            colors = OutlinedTextFieldDefaults.colors(
                focusedContainerColor = JestyColors.Background,
                unfocusedContainerColor = JestyColors.Surface,
                focusedBorderColor = JestyColors.Accent,
                unfocusedBorderColor = JestyColors.Line,
            ),
        )
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            PillButton(
                text = if (viewModel.libraryLocationBusy) "Saving…" else "Save folder",
                enabled = libraryPath.isNotBlank() && libraryPath != location?.path && !viewModel.libraryLocationBusy,
                secondary = true,
                onClick = { viewModel.updateLibraryLocation(libraryPath) },
            )
            val defaultPath = location?.defaultPath
            if (defaultPath != null && defaultPath != location?.path) {
                TextButton(onClick = { libraryPath = defaultPath }) {
                    Text("Use default", color = JestyColors.Accent, fontSize = 12.sp)
                }
            }
        }
        Text(
            "Changing the folder does not move existing files, and the next scan only looks at the new folder.",
            color = JestyColors.Muted,
            fontSize = 11.sp,
        )
        NoticeNote(viewModel.libraryLocationNotice)
        ErrorNote(viewModel.libraryLocationError)
    }

    ProfileSectionBlock("Library tools") {
        Text(
            "Rescans tags and folders on disk, fills in missing genres, album names and covers through Deezer, and analyses audio for tempo, energy and mood in one step.",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        val genreStatus = viewModel.genreStatus
        val analysisStatus = viewModel.analysisStatus
        val anyRunning = viewModel.scanBusy ||
            viewModel.genreBusy ||
            genreStatus?.running == true ||
            viewModel.analysisBusy ||
            analysisStatus?.running == true

        viewModel.scanMessage?.let { message ->
            Text(message, color = JestyColors.Accent, fontSize = 12.sp)
        }
        if (genreStatus != null) {
            Text(
                if (genreStatus.running) {
                    "Looking up genres ${genreStatus.processed}${if (genreStatus.total > 0) " / ${genreStatus.total}" else ""}…"
                } else {
                    genreStatus.message ?: "${genreStatus.tagged} songs have a genre."
                },
                color = JestyColors.Text,
                fontWeight = FontWeight.SemiBold,
                fontSize = 12.sp,
            )
            if (genreStatus.running && genreStatus.total > 0) {
                LinearProgressIndicator(
                    progress = { genreStatus.processed.toFloat() / genreStatus.total.coerceAtLeast(1) },
                    modifier = Modifier.fillMaxWidth(),
                    color = JestyColors.Accent,
                    trackColor = JestyColors.Line,
                )
            }
        }
        ErrorNote(viewModel.genreError)
        if (analysisStatus != null) {
            Text(
                if (analysisStatus.running) {
                    "Analyzing ${analysisStatus.processed}${if (analysisStatus.total > 0) " / ${analysisStatus.total}" else ""}…"
                } else {
                    analysisStatus.message ?: "${analysisStatus.analyzed} songs analyzed."
                },
                color = JestyColors.Text,
                fontWeight = FontWeight.SemiBold,
                fontSize = 12.sp,
            )
            if (analysisStatus.running && analysisStatus.total > 0) {
                LinearProgressIndicator(
                    progress = { analysisStatus.processed.toFloat() / analysisStatus.total.coerceAtLeast(1) },
                    modifier = Modifier.fillMaxWidth(),
                    color = JestyColors.Accent,
                    trackColor = JestyColors.Line,
                )
            }
        }
        ErrorNote(viewModel.analysisError)
        PillButton(
            text = when {
                viewModel.scanBusy -> "Scanning…"
                anyRunning -> "Updating…"
                else -> "Update library"
            },
            enabled = !anyRunning,
            onClick = { viewModel.updateLibraryAll() },
        )
    }
}

@Composable
fun AdminServerSettingsSection(viewModel: JestyViewModel) {
    if (viewModel.tokens?.role != "admin") return
    ProfileSectionBlock("Server") {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Require an invite code", color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                Text(
                    "New accounts need a code from you before they can join this server.",
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                )
            }
            Switch(
                checked = viewModel.requireInvite,
                enabled = !viewModel.settingsBusy,
                onCheckedChange = { viewModel.updateRequireInvite(it) },
                colors = SwitchDefaults.colors(
                    checkedThumbColor = Color.White,
                    checkedTrackColor = JestyColors.Accent,
                ),
            )
        }
        if (viewModel.settingsBusy) {
            Text("Saving…", color = JestyColors.Secondary, fontSize = 12.sp)
        }
        ErrorNote(viewModel.settingsError)
    }
}

@Composable
fun AdminInvitesSection(viewModel: JestyViewModel) {
    if (viewModel.tokens?.role != "admin") return
    val context = LocalContext.current
    var showCreate by remember { mutableStateOf(false) }
    var note by remember { mutableStateOf("") }
    var days by remember { mutableStateOf("") }
    var maxUses by remember { mutableStateOf("") }

    ProfileSectionBlock("Invite friends") {
        Text(
            "Share a code so someone can create an account on your server.",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        if (viewModel.invites.isEmpty()) {
            Text("No invite codes yet.", color = JestyColors.Muted, fontSize = 12.sp)
        }
        viewModel.invites.forEachIndexed { index, invite ->
            if (index > 0) HorizontalDivider(color = JestyColors.Line)
            Column(
                Modifier
                    .fillMaxWidth()
                    .padding(vertical = 4.dp),
                verticalArrangement = Arrangement.spacedBy(4.dp),
            ) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        invite.code,
                        color = JestyColors.Text,
                        fontWeight = FontWeight.Bold,
                        fontSize = 14.sp,
                        modifier = Modifier.weight(1f),
                    )
                    PillButton(
                        text = "Copy",
                        secondary = true,
                        onClick = { copyToClipboard(context, "Invite code", invite.code) },
                    )
                    Spacer(Modifier.width(6.dp))
                    PillButton(
                        text = "Revoke",
                        secondary = true,
                        onClick = { viewModel.revokeInvite(invite.id) },
                    )
                }
                val detail = buildList {
                    if (!invite.note.isNullOrBlank()) add(invite.note)
                    val uses = if (invite.maxUses != null) "${invite.useCount}/${invite.maxUses} uses" else "${invite.useCount} uses"
                    add(uses)
                    invite.expiresAt?.takeIf { it.isNotBlank() }?.let { add("expires ${it.take(10)}") }
                    invite.lastUsedByUsername?.takeIf { it.isNotBlank() }?.let { add("last used by $it") }
                }.joinToString(" · ")
                Text(detail, color = JestyColors.Muted, fontSize = 11.sp)
            }
        }
        ErrorNote(viewModel.adminError)
        PillButton(text = "Create code", onClick = { showCreate = true })
    }
    if (showCreate) {
        AlertDialog(
            onDismissRequest = { showCreate = false },
            containerColor = JestyColors.Surface,
            title = { Text("Create invite code", color = JestyColors.Text) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = note,
                        onValueChange = { note = it },
                        label = { Text("Note (optional)") },
                        singleLine = true,
                    )
                    OutlinedTextField(
                        value = days,
                        onValueChange = { days = it.filter(Char::isDigit) },
                        label = { Text("Expires in days (optional)") },
                        singleLine = true,
                    )
                    OutlinedTextField(
                        value = maxUses,
                        onValueChange = { maxUses = it.filter(Char::isDigit) },
                        label = { Text("Max uses (optional)") },
                        singleLine = true,
                    )
                }
            },
            confirmButton = {
                TextButton(onClick = {
                    viewModel.createInvite(
                        note = note.takeIf { it.isNotBlank() },
                        expiresInDays = days.toIntOrNull(),
                        maxUses = maxUses.toIntOrNull(),
                    )
                    note = ""
                    days = ""
                    maxUses = ""
                    showCreate = false
                }) {
                    Text("Create", color = JestyColors.Accent)
                }
            },
            dismissButton = {
                TextButton(onClick = { showCreate = false }) {
                    Text("Cancel", color = JestyColors.Secondary)
                }
            },
        )
    }
}

@Composable
fun AdminAccountsSection(viewModel: JestyViewModel) {
    if (viewModel.tokens?.role != "admin") return
    val context = LocalContext.current
    val currentUserId = viewModel.accountProfile?.userId ?: viewModel.tokens?.userId
    ProfileSectionBlock("Accounts") {
        Text(
            "Reset a password for someone who forgot theirs. Their devices are signed out and the new password is shown once to pass along.",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        viewModel.passwordReset?.let { reset ->
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(
                    "New password for ${reset.username}",
                    color = JestyColors.Text,
                    fontWeight = FontWeight.SemiBold,
                    fontSize = 13.sp,
                )
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        reset.password,
                        color = JestyColors.Text,
                        fontWeight = FontWeight.Bold,
                        fontSize = 15.sp,
                        modifier = Modifier.weight(1f),
                    )
                    PillButton(
                        text = "Copy",
                        secondary = true,
                        onClick = { copyToClipboard(context, "Password", reset.password) },
                    )
                }
            }
        }
        if (viewModel.adminUsers.isEmpty()) {
            Text("No other accounts yet.", color = JestyColors.Muted, fontSize = 12.sp)
        }
        viewModel.adminUsers.forEachIndexed { index, user ->
            if (index > 0) HorizontalDivider(color = JestyColors.Line)
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(vertical = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(Modifier.weight(1f)) {
                    Text(user.username, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 13.sp)
                    val detail = buildList {
                        add(user.email?.takeIf { it.isNotBlank() } ?: "No email")
                        add(if (user.role == "admin") "Administrator" else "User")
                        if (user.id == currentUserId) add("that is you")
                        if (user.locked) add("Locked")
                    }.joinToString(" · ")
                    Text(detail, color = JestyColors.Muted, fontSize = 11.sp)
                }
                if (user.id != currentUserId) {
                    PillButton(
                        text = if (viewModel.resetBusyId == user.id) "Resetting…" else "Reset",
                        secondary = true,
                        enabled = viewModel.resetBusyId == null,
                        onClick = { viewModel.resetUserPassword(user.id) },
                    )
                }
            }
        }
        ErrorNote(viewModel.adminError)
    }
}
