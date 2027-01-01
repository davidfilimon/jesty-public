package com.jesty.android

import android.content.Intent
import android.net.Uri
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.itemsIndexed as gridItemsIndexed
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.ChevronRight
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.ExitToApp
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Public
import androidx.compose.material.icons.filled.Favorite
import androidx.compose.material.icons.filled.FavoriteBorder
import androidx.compose.material.icons.filled.Groups
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.LibraryMusic
import androidx.compose.material.icons.filled.Notifications
import androidx.compose.material.icons.filled.People
import androidx.compose.material.icons.filled.Person
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.PlaylistPlay
import androidx.compose.material.icons.filled.QueueMusic
import androidx.compose.material.icons.filled.Radio
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Repeat
import androidx.compose.material.icons.filled.Schedule
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Shuffle
import androidx.compose.material.icons.filled.Sort
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationBarItemDefaults
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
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
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import coil.compose.AsyncImage
import coil.request.ImageRequest
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.util.concurrent.atomic.AtomicLong
import java.util.Calendar
import kotlin.math.max
import kotlin.math.roundToInt

@Composable
fun JestyRoot(viewModel: JestyViewModel) {
    if (viewModel.tokens == null) {
        LoginScreen(viewModel)
    } else {
        MainScreen(viewModel)
    }
}

private fun formatServerHost(raw: String): String {
    val trimmed = raw.trim()
    if (trimmed.isEmpty()) return "Set server"
    return try {
        val uri = Uri.parse(trimmed)
        val host = uri.host
        if (!host.isNullOrBlank()) {
            if (uri.port > 0) "$host:${uri.port}" else host
        } else trimmed
    } catch (_: Exception) {
        trimmed
    }
}

@Composable
private fun ArtistSearchArtwork(artist: ArtistSearchResult) {
    Box(
        modifier = Modifier
            .size(40.dp)
            .clip(CircleShape)
            .background(JestyColors.Accent.copy(alpha = 0.14f)),
        contentAlignment = Alignment.Center,
    ) {
        val url = artist.pictureUrl?.trim().orEmpty()
        // Keep the icon underneath so a failed or offline image load still
        // leaves a visible fallback instead of an empty circle.
        Icon(
            Icons.Default.LibraryMusic,
            contentDescription = null,
            tint = JestyColors.Accent,
            modifier = Modifier.size(18.dp),
        )
        if (url.startsWith("http://", ignoreCase = true) || url.startsWith("https://", ignoreCase = true)) {
            AsyncImage(
                model = url,
                contentDescription = null,
                contentScale = ContentScale.Crop,
                modifier = Modifier.fillMaxSize(),
            )
        }
    }
}

@Composable
private fun LoginPrimaryButton(
    text: String,
    enabled: Boolean,
    loading: Boolean = false,
    onClick: () -> Unit,
) {
    Box(
        modifier = Modifier
            .fillMaxWidth()
            .height(46.dp)
            .clip(RoundedCornerShape(8.dp))
            .background(if (!enabled || loading) JestyColors.Accent.copy(alpha = 0.6f) else JestyColors.Accent)
            .clickable(enabled = enabled && !loading) { onClick() },
        contentAlignment = Alignment.Center,
    ) {
        if (loading) {
            CircularProgressIndicator(
                modifier = Modifier.size(20.dp),
                color = Color.White,
                strokeWidth = 2.dp,
            )
        } else {
            Text(
                text = text,
                color = Color.White,
                fontSize = 14.sp,
                fontWeight = FontWeight.SemiBold,
            )
        }
    }
}

@Composable
private fun ScanQrButton(onClick: () -> Unit) {
    Row(
        modifier = Modifier
            .clip(RoundedCornerShape(8.dp))
            .clickable { onClick() }
            .padding(vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Icon(
            Icons.Default.QrCodeScanner,
            contentDescription = null,
            tint = JestyColors.Accent,
            modifier = Modifier.size(16.dp),
        )
        Text(
            text = "Scan QR",
            color = JestyColors.Accent,
            fontSize = 13.sp,
            fontWeight = FontWeight.SemiBold,
        )
    }
}

private fun isHttpServerUrl(raw: String): Boolean {
    val uri = Uri.parse(raw.trim())
    val scheme = uri.scheme?.lowercase()
    return (scheme == "http" || scheme == "https") && !uri.host.isNullOrBlank()
}

@Composable
fun LoginScreen(viewModel: JestyViewModel) {
    var server by remember { mutableStateOf("") }
    var serverName by remember { mutableStateOf("") }
    var username by remember { mutableStateOf("") }
    var password by remember { mutableStateOf("") }
    var email by remember { mutableStateOf("") }
    var invite by remember { mutableStateOf("") }
    var creating by remember { mutableStateOf(false) }
    var showPassword by remember { mutableStateOf(false) }
    var showServers by remember { mutableStateOf(false) }
    var addingServer by remember { mutableStateOf(false) }
    var addServerAddress by remember { mutableStateOf("") }
    var addServerName by remember { mutableStateOf("") }
    var renamingUrl by remember { mutableStateOf<String?>(null) }
    var renameText by remember { mutableStateOf("") }
    var scanForAdd by remember { mutableStateOf(false) }
    var checkingServer by remember { mutableStateOf(false) }
    var serverError by remember { mutableStateOf<String?>(null) }
    var checkingAdd by remember { mutableStateOf(false) }
    var addServerError by remember { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()
    val setupRequired = viewModel.savedServers.isEmpty()
    var pendingConnectPrompt by remember { mutableStateOf<String?>(null) }
    var pendingConnectPromptInvite by remember { mutableStateOf<String?>(null) }

    LaunchedEffect(viewModel.pendingConnectUrl, viewModel.pendingConnectInvite) {
        val url = viewModel.pendingConnectUrl
        if (!url.isNullOrBlank()) {
            val cleaned = url.trim().trimEnd('/')
            if (isHttpServerUrl(cleaned)) {
                pendingConnectPrompt = cleaned
                pendingConnectPromptInvite = viewModel.pendingConnectInvite
            } else {
                viewModel.consumeConnectUrl()
            }
        }
    }

    LaunchedEffect(viewModel.authError) {
        val err = viewModel.authError?.lowercase().orEmpty()
        if (("server" in err || "connect" in err || "host" in err) && viewModel.savedServers.isNotEmpty()) {
            showServers = true
        }
    }

    val scanner = rememberLauncherForActivityResult(ScanContract()) { result ->
        val contents = result.contents
        if (!contents.isNullOrBlank()) {
            try {
                val uri = Uri.parse(contents)
                val scheme = uri.scheme?.lowercase()
                val scannedUrl = when {
                    scheme == "jesty" && uri.host?.lowercase() == "connect" -> uri.getQueryParameter("url")
                    scheme == "http" || scheme == "https" -> contents.trim()
                    else -> null
                }
                if (!scannedUrl.isNullOrBlank()) {
                    val cleaned = normalizeServerAddress(scannedUrl)
                    if (isHttpServerUrl(cleaned)) {
                        if (scanForAdd) {
                            addServerAddress = cleaned
                            addingServer = true
                            showServers = true
                        } else {
                            server = cleaned
                        }
                        val inviteCode = if (uri.scheme == "jesty" && uri.host == "connect") {
                            uri.getQueryParameter("invite")
                        } else {
                            null
                        }
                        if (!inviteCode.isNullOrBlank()) {
                            invite = inviteCode
                            creating = true
                        }
                    }
                }
            } catch (_: Exception) {
                // Ignore malformed QR contents.
            }
        }
    }

    fun launchScanner(forAdd: Boolean) {
        scanForAdd = forAdd
        val options = ScanOptions()
        options.setDesiredBarcodeFormats(ScanOptions.QR_CODE)
        options.setPrompt("Scan the Jesty connect QR")
        options.setBeepEnabled(false)
        options.setOrientationLocked(false)
        scanner.launch(options)
    }

    val fieldShape = RoundedCornerShape(8.dp)
    val fieldColors = OutlinedTextFieldDefaults.colors(
        focusedContainerColor = JestyColors.Background,
        unfocusedContainerColor = JestyColors.Surface,
        focusedBorderColor = JestyColors.Accent,
        unfocusedBorderColor = JestyColors.Line,
        focusedTextColor = JestyColors.Text,
        unfocusedTextColor = JestyColors.Text,
        cursorColor = JestyColors.Accent,
    )

    pendingConnectPrompt?.let { targetUrl ->
        AlertDialog(
            onDismissRequest = {
                pendingConnectPrompt = null
                pendingConnectPromptInvite = null
                viewModel.consumeConnectUrl()
            },
            title = { Text("Connect to this server?") },
            text = {
                Column {
                    Text("Jesty will use and remember this server:", fontSize = 13.sp)
                    Spacer(Modifier.height(8.dp))
                    Text(targetUrl, fontWeight = FontWeight.SemiBold, fontSize = 13.sp)
                    pendingConnectPromptInvite?.takeIf { it.isNotBlank() }?.let { code ->
                        Spacer(Modifier.height(8.dp))
                        Text("Invite code: $code", fontSize = 12.sp)
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = {
                    server = targetUrl
                    viewModel.rememberServer(targetUrl)
                    viewModel.updateServerUrl(targetUrl)
                    pendingConnectPromptInvite?.takeIf { it.isNotBlank() }?.let { code ->
                        invite = code
                        creating = true
                    }
                    pendingConnectPrompt = null
                    pendingConnectPromptInvite = null
                    viewModel.consumeConnectUrl()
                }) {
                    Text("Connect")
                }
            },
            dismissButton = {
                TextButton(onClick = {
                    pendingConnectPrompt = null
                    pendingConnectPromptInvite = null
                    viewModel.consumeConnectUrl()
                }) {
                    Text("Cancel")
                }
            },
        )
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(JestyColors.Background),
    ) {
        Column(
            modifier = Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 24.dp, vertical = 52.dp),
            horizontalAlignment = Alignment.Start,
        ) {
            JestyLogo(34.dp)
            Spacer(Modifier.height(14.dp))

            if (setupRequired) {
                Text(
                    text = "Add your server",
                    color = JestyColors.Text,
                    fontSize = 28.sp,
                    fontWeight = FontWeight.Bold,
                )
                Spacer(Modifier.height(8.dp))
                Text(
                    text = "Enter your Jesty server address to continue.",
                    color = JestyColors.Secondary,
                    fontSize = 13.sp,
                )
                Spacer(Modifier.height(18.dp))
                Text(
                    text = "Server address",
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Medium,
                )
                Spacer(Modifier.height(6.dp))
                OutlinedTextField(
                    value = server,
                    onValueChange = {
                        server = it
                        serverError = null
                    },
                    placeholder = { Text("https://my-server.example", color = JestyColors.Muted) },
                    modifier = Modifier.fillMaxWidth(),
                    singleLine = true,
                    shape = fieldShape,
                    colors = fieldColors,
                )
                Spacer(Modifier.height(12.dp))
                Text(
                    text = "Server name (optional)",
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Medium,
                )
                Spacer(Modifier.height(6.dp))
                OutlinedTextField(
                    value = serverName,
                    onValueChange = { serverName = it },
                    placeholder = { Text("e.g. Home server", color = JestyColors.Muted) },
                    modifier = Modifier.fillMaxWidth(),
                    singleLine = true,
                    shape = fieldShape,
                    colors = fieldColors,
                )
                serverError?.let { message ->
                    Spacer(Modifier.height(10.dp))
                    Text(message, color = JestyColors.Accent, fontSize = 12.sp)
                }
                Spacer(Modifier.height(18.dp))
                LoginPrimaryButton(
                    text = if (checkingServer) "Checking…" else "Use server",
                    enabled = server.isNotBlank() && !checkingServer,
                ) {
                    if (!checkingServer) {
                        val url = normalizeServerAddress(server)
                        checkingServer = true
                        serverError = null
                        scope.launch {
                            val reachable = viewModel.isServerReachable(url)
                            checkingServer = false
                            if (!reachable) {
                                serverError = "Could not reach a Jesty server at this address. Check the address and that the server is running."
                                return@launch
                            }
                            viewModel.rememberServer(url, serverName)
                            viewModel.updateServerUrl(url)
                            server = url
                            serverName = ""
                        }
                    }
                }
                Spacer(Modifier.height(10.dp))
                ScanQrButton { launchScanner(false) }
            } else {
                Text(
                    text = if (creating) "Create account" else "Sign in",
                    color = JestyColors.Text,
                    fontSize = 28.sp,
                    fontWeight = FontWeight.Bold,
                )
                Spacer(Modifier.height(18.dp))

                // Sign in / Create account segmented switcher matching desktop.
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(8.dp))
                        .background(JestyColors.Surface)
                        .border(1.dp, JestyColors.Line, RoundedCornerShape(8.dp))
                        .padding(3.dp),
                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    listOf(false to "Sign in", true to "Create account").forEach { (isCreate, title) ->
                        val selected = creating == isCreate
                        Box(
                            modifier = Modifier
                                .weight(1f)
                                .clip(RoundedCornerShape(6.dp))
                                .background(if (selected) JestyColors.SurfaceElevated else Color.Transparent)
                                .clickable { creating = isCreate }
                                .padding(vertical = 8.dp),
                            contentAlignment = Alignment.Center,
                        ) {
                            Text(
                                text = title,
                                color = if (selected) JestyColors.Text else JestyColors.Secondary,
                                fontSize = 13.sp,
                                fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Medium,
                            )
                        }
                    }
                }

                Spacer(Modifier.height(18.dp))
                Text(
                    text = if (creating) "Username" else "Username or email",
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Medium,
                )
                Spacer(Modifier.height(6.dp))
                OutlinedTextField(
                    value = username,
                    onValueChange = { username = it },
                    placeholder = { Text("Your username", color = JestyColors.Muted) },
                    modifier = Modifier.fillMaxWidth(),
                    singleLine = true,
                    shape = fieldShape,
                    colors = fieldColors,
                )

                if (creating) {
                    Spacer(Modifier.height(12.dp))
                    Text("Email", color = JestyColors.Secondary, fontSize = 12.sp, fontWeight = FontWeight.Medium)
                    Spacer(Modifier.height(6.dp))
                    OutlinedTextField(
                        value = email,
                        onValueChange = { email = it },
                        placeholder = { Text("you@example.com", color = JestyColors.Muted) },
                        modifier = Modifier.fillMaxWidth(),
                        singleLine = true,
                        shape = fieldShape,
                        colors = fieldColors,
                    )

                    Spacer(Modifier.height(12.dp))
                    Text("Invite code (optional)", color = JestyColors.Secondary, fontSize = 12.sp, fontWeight = FontWeight.Medium)
                    Spacer(Modifier.height(6.dp))
                    OutlinedTextField(
                        value = invite,
                        onValueChange = { invite = it },
                        placeholder = { Text("Ask the server admin for a code", color = JestyColors.Muted) },
                        modifier = Modifier.fillMaxWidth(),
                        singleLine = true,
                        shape = fieldShape,
                        colors = fieldColors,
                    )
                }

                Spacer(Modifier.height(12.dp))
                Text("Password", color = JestyColors.Secondary, fontSize = 12.sp, fontWeight = FontWeight.Medium)
                Spacer(Modifier.height(6.dp))
                OutlinedTextField(
                    value = password,
                    onValueChange = { password = it },
                    placeholder = {
                        Text(
                            if (creating) "At least 12 characters" else "Your password",
                            color = JestyColors.Muted,
                        )
                    },
                    modifier = Modifier.fillMaxWidth(),
                    singleLine = true,
                    shape = fieldShape,
                    colors = fieldColors,
                    visualTransformation = if (showPassword) VisualTransformation.None else PasswordVisualTransformation(),
                    trailingIcon = {
                        IconButton(onClick = { showPassword = !showPassword }) {
                            Icon(
                                imageVector = if (showPassword) Icons.Default.VisibilityOff else Icons.Default.Visibility,
                                contentDescription = if (showPassword) "Hide password" else "Show password",
                                tint = JestyColors.Secondary,
                            )
                        }
                    },
                )

                viewModel.authError?.let { message ->
                    Spacer(Modifier.height(10.dp))
                    Text(message, color = JestyColors.Accent, fontSize = 12.sp)
                }

                Spacer(Modifier.height(18.dp))
                LoginPrimaryButton(
                    text = if (creating) "Create account" else "Sign in",
                    enabled = true,
                    loading = viewModel.signingIn,
                ) {
                    val url = normalizeServerAddress(server)
                    if (url.isNotEmpty()) {
                        server = url
                        viewModel.rememberServer(url)
                        viewModel.updateServerUrl(url)
                    }
                    if (creating) {
                        viewModel.register(username, email, password, invite)
                    } else {
                        viewModel.login(username, password)
                    }
                }
            }
        }

        if (!setupRequired) {
            IconButton(
                onClick = { showServers = true },
                modifier = Modifier
                    .align(Alignment.TopEnd)
                    .padding(top = 12.dp, end = 12.dp),
            ) {
                Icon(
                    Icons.Default.Public,
                    contentDescription = "Servers",
                    tint = JestyColors.Secondary,
                )
            }
        }

        if (showServers) {
            Dialog(onDismissRequest = { showServers = false }) {
                Surface(
                    shape = RoundedCornerShape(12.dp),
                    color = JestyColors.Surface,
                    modifier = Modifier
                        .fillMaxWidth()
                        .border(1.dp, JestyColors.Line, RoundedCornerShape(12.dp)),
                ) {
                    Column(
                        modifier = Modifier
                            .padding(16.dp)
                            .verticalScroll(rememberScrollState()),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                "Servers",
                                color = JestyColors.Text,
                                fontSize = 18.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier.weight(1f),
                            )
                            TextButton(onClick = { addingServer = !addingServer }) {
                                Text(
                                    if (addingServer) "Cancel" else "Add server",
                                    color = JestyColors.Accent,
                                )
                            }
                        }
                        Spacer(Modifier.height(6.dp))

                        viewModel.savedServers.forEach { saved ->
                            val label = saved.name.ifBlank { formatServerHost(saved.url) }
                            if (renamingUrl == saved.url) {
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(vertical = 4.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                                ) {
                                    OutlinedTextField(
                                        value = renameText,
                                        onValueChange = { renameText = it },
                                        placeholder = { Text("Server name", color = JestyColors.Muted) },
                                        singleLine = true,
                                        shape = fieldShape,
                                        colors = fieldColors,
                                        modifier = Modifier.weight(1f),
                                    )
                                    TextButton(onClick = {
                                        viewModel.renameServer(saved.url, renameText)
                                        renamingUrl = null
                                    }) {
                                        Text("Save", color = JestyColors.Accent)
                                    }
                                    TextButton(onClick = { renamingUrl = null }) {
                                        Text("Cancel", color = JestyColors.Secondary)
                                    }
                                }
                            } else {
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(vertical = 4.dp)
                                        .clip(RoundedCornerShape(8.dp))
                                        .background(JestyColors.Background)
                                        .border(
                                            1.dp,
                                            if (saved.url == server) JestyColors.Accent else JestyColors.Line,
                                            RoundedCornerShape(8.dp),
                                        )
                                        .padding(start = 10.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Column(
                                        modifier = Modifier
                                            .weight(1f)
                                            .clickable {
                                                viewModel.selectServer(saved.url)
                                                server = saved.url
                                                showServers = false
                                                addingServer = false
                                            }
                                            .padding(vertical = 8.dp),
                                    ) {
                                        Text(
                                            text = label,
                                            color = JestyColors.Text,
                                            fontSize = 13.sp,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                        if (saved.name.isNotBlank()) {
                                            Text(
                                                text = saved.url,
                                                color = JestyColors.Muted,
                                                fontSize = 11.sp,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                        }
                                    }
                                    TextButton(onClick = {
                                        renamingUrl = saved.url
                                        renameText = saved.name
                                    }) {
                                        Text("Rename", color = JestyColors.Secondary, fontSize = 12.sp)
                                    }
                                    TextButton(onClick = {
                                        viewModel.removeServer(saved.url)
                                        if (viewModel.savedServers.isEmpty()) {
                                            showServers = false
                                            addingServer = false
                                            server = ""
                                        } else if (server == saved.url) {
                                            val next = viewModel.savedServers.first()
                                            viewModel.selectServer(next.url)
                                            server = next.url
                                        }
                                    }) {
                                        Text("Remove", color = JestyColors.Secondary, fontSize = 12.sp)
                                    }
                                }
                            }
                        }

                        if (addingServer) {
                            Spacer(Modifier.height(12.dp))
                            Text(
                                "Server address",
                                color = JestyColors.Secondary,
                                fontSize = 12.sp,
                                fontWeight = FontWeight.Medium,
                            )
                            Spacer(Modifier.height(6.dp))
                            OutlinedTextField(
                                value = addServerAddress,
                                onValueChange = {
                                    addServerAddress = it
                                    addServerError = null
                                },
                                placeholder = { Text("https://my-server.example", color = JestyColors.Muted) },
                                modifier = Modifier.fillMaxWidth(),
                                singleLine = true,
                                shape = fieldShape,
                                colors = fieldColors,
                            )
                            Spacer(Modifier.height(12.dp))
                            Text(
                                "Server name (optional)",
                                color = JestyColors.Secondary,
                                fontSize = 12.sp,
                                fontWeight = FontWeight.Medium,
                            )
                            Spacer(Modifier.height(6.dp))
                            OutlinedTextField(
                                value = addServerName,
                                onValueChange = { addServerName = it },
                                placeholder = { Text("e.g. Home server", color = JestyColors.Muted) },
                                modifier = Modifier.fillMaxWidth(),
                                singleLine = true,
                                shape = fieldShape,
                                colors = fieldColors,
                            )
                            addServerError?.let { message ->
                                Spacer(Modifier.height(10.dp))
                                Text(message, color = JestyColors.Accent, fontSize = 12.sp)
                            }
                            Spacer(Modifier.height(12.dp))
                            LoginPrimaryButton(
                                text = if (checkingAdd) "Checking…" else "Use server",
                                enabled = addServerAddress.isNotBlank() && !checkingAdd,
                            ) {
                                if (!checkingAdd) {
                                    val url = normalizeServerAddress(addServerAddress)
                                    checkingAdd = true
                                    addServerError = null
                                    scope.launch {
                                        val reachable = viewModel.isServerReachable(url)
                                        checkingAdd = false
                                        if (!reachable) {
                                            addServerError = "Could not reach a Jesty server at this address. Check the address and that the server is running."
                                            return@launch
                                        }
                                        viewModel.rememberServer(url, addServerName)
                                        viewModel.updateServerUrl(url)
                                        server = url
                                        addServerAddress = ""
                                        addServerName = ""
                                        addingServer = false
                                        showServers = false
                                    }
                                }
                            }
                            Spacer(Modifier.height(6.dp))
                            ScanQrButton { launchScanner(true) }
                        }

                        Spacer(Modifier.height(12.dp))
                        TextButton(onClick = { showServers = false }) {
                            Text("Done", color = JestyColors.Accent)
                        }
                    }
                }
            }
        }
    }
}

private enum class MainTab(val label: String, val icon: ImageVector) {
    Home("Home", Icons.Default.Home),
    Library("Library", Icons.Default.LibraryMusic),
    Playlists("Playlists", Icons.Default.PlaylistPlay),
    Radio("Radio", Icons.Default.Radio),
    Friends("Friends", Icons.Default.People),
}

@Composable
fun MainScreen(viewModel: JestyViewModel) {
    var tab by remember { mutableStateOf(MainTab.Home) }
    var showProfile by remember { mutableStateOf(false) }
    var showNowPlaying by remember { mutableStateOf(false) }
    var showRecap by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) {
        viewModel.checkForUpdates(silent = true)
    }
    LaunchedEffect(Unit) {
        while (true) {
            if (viewModel.tokens?.role == "admin") {
                viewModel.loadGenreLookup()
                viewModel.loadAudioAnalysis()
            } else {
                // Regular listeners only get read-only progress so the import
                // button can warn before an upload ends in a 409.
                viewModel.loadLibraryStatus()
            }
            val running = viewModel.genreStatus?.running == true || viewModel.analysisStatus?.running == true
            delay(if (running) 2000 else 20_000)
        }
    }
    // A local play marked Home stale; rebuild it when Home is visible.
    LaunchedEffect(tab, viewModel.homeStale) {
        if (tab == MainTab.Home && viewModel.homeStale) viewModel.loadHome()
    }
    if (showProfile) {
        ProfileScreen(viewModel, onOpenRecap = { showRecap = true }, onClose = { showProfile = false })
        if (showRecap) {
            RecapDialog(viewModel) { showRecap = false }
        }
        return
    }

    Scaffold(
        containerColor = JestyColors.Background,
        bottomBar = {
            Column {
                PlayerBar(viewModel) { showNowPlaying = true }
                NavigationBar(containerColor = JestyColors.Surface, tonalElevation = 0.dp) {
                    MainTab.entries.forEach { item ->
                        NavigationBarItem(
                            selected = tab == item,
                            onClick = { tab = item },
                            icon = {
                                if (item == MainTab.Friends && viewModel.unreadMessages > 0) {
                                    Box {
                                        Icon(item.icon, contentDescription = item.label)
                                        Text(
                                            text = if (viewModel.unreadMessages > 9) "9+" else viewModel.unreadMessages.toString(),
                                            color = Color.White,
                                            fontSize = 8.sp,
                                            fontWeight = FontWeight.Bold,
                                            modifier = Modifier
                                                .align(Alignment.TopEnd)
                                                .clip(CircleShape)
                                                .background(JestyColors.Accent)
                                                .padding(horizontal = 3.dp),
                                        )
                                    }
                                } else {
                                    Icon(item.icon, contentDescription = item.label)
                                }
                            },
                            label = { Text(item.label, fontSize = 10.sp) },
                            colors = NavigationBarItemDefaults.colors(
                                selectedIconColor = JestyColors.Accent,
                                selectedTextColor = JestyColors.Accent,
                                // Match iOS: only the icon and label change colour, no pill behind them.
                                indicatorColor = Color.Transparent,
                                unselectedIconColor = JestyColors.Muted,
                                unselectedTextColor = JestyColors.Muted,
                            ),
                        )
                    }
                }
            }
        },
    ) { padding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(padding),
        ) {
            val analysis = viewModel.analysisStatus
            val genre = viewModel.genreStatus
            if (analysis?.running == true || genre?.running == true) {
                val analyzing = analysis?.running == true
                val processed = if (analyzing) analysis?.processed ?: 0 else genre?.processed ?: 0
                val total = if (analyzing) analysis?.total ?: 0 else genre?.total ?: 0
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .background(JestyColors.SurfaceElevated)
                        .padding(horizontal = 14.dp, vertical = 7.dp),
                ) {
                    Text(
                        if (analyzing) "Analyzing audio" else "Updating library metadata",
                        color = JestyColors.Text,
                        fontWeight = FontWeight.SemiBold,
                        fontSize = 12.sp,
                    )
                    Text(
                        if (total > 0) "$processed of $total songs" else "Reading the library…",
                        color = JestyColors.Secondary,
                        fontSize = 11.sp,
                    )
                    if (total > 0) {
                        Spacer(Modifier.height(4.dp))
                        LinearProgressIndicator(
                            progress = { processed.toFloat() / total.coerceAtLeast(1) },
                            modifier = Modifier.fillMaxWidth(),
                            color = JestyColors.Accent,
                            trackColor = JestyColors.Line,
                        )
                    }
                }
            }
            val update = viewModel.availableUpdate
            if (update != null) {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .background(JestyColors.SurfaceElevated)
                        .clickable { viewModel.updateAction() }
                        .padding(horizontal = 14.dp, vertical = 8.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Icon(Icons.Default.Download, contentDescription = null, tint = JestyColors.Accent, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(8.dp))
                        Text(
                            "Jesty ${update.version} is available",
                            color = JestyColors.Text,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 12.sp,
                            modifier = Modifier.weight(1f),
                        )
                        Text(
                            if (viewModel.updateDownloading) "Updating…" else "Update",
                            color = JestyColors.Accent,
                            fontWeight = FontWeight.Bold,
                            fontSize = 12.sp,
                        )
                    }
                    if (viewModel.updateDownloading) {
                        LinearProgressIndicator(
                            progress = { viewModel.updateProgress },
                            modifier = Modifier.fillMaxWidth(),
                            color = JestyColors.Accent,
                            trackColor = JestyColors.Line,
                        )
                    }
                    viewModel.updateError?.let { message ->
                        Text(message, color = JestyColors.Accent, fontSize = 11.sp)
                    }
                    if (viewModel.updateError == null) {
                        viewModel.updateNotice?.let { message ->
                            Text(message, color = JestyColors.Secondary, fontSize = 11.sp)
                        }
                    }
                }
            }
            Box(Modifier.fillMaxSize()) {
                when (tab) {
                    MainTab.Home -> HomeScreen(viewModel) { showProfile = true }
                    MainTab.Library -> LibraryScreen(viewModel) { showProfile = true }
                    MainTab.Playlists -> PlaylistsScreen(viewModel) { showProfile = true }
                    MainTab.Radio -> RadioScreen(viewModel) { showProfile = true }
                    MainTab.Friends -> FriendsScreen(viewModel) { showProfile = true }
                }
            }
        }
    }
    if (showNowPlaying) {
        NowPlayingDialog(viewModel) { showNowPlaying = false }
    }
    if (showRecap) {
        RecapDialog(viewModel) { showRecap = false }
    }
    val taste = viewModel.tasteProfile
    val libraryHasSongs = viewModel.songs.isNotEmpty() ||
        (viewModel.libraryMeta?.songCount ?: 0) > 0
    val showTasteOnboarding = viewModel.tokens != null &&
        taste != null &&
        !taste.configured &&
        libraryHasSongs &&
        !viewModel.loadingLibrary
    var tasteBusy by remember { mutableStateOf(false) }
    var tasteError by remember { mutableStateOf<String?>(null) }
    val tasteScope = rememberCoroutineScope()
    if (showTasteOnboarding && taste != null) {
        val saveTaste: (List<String>, List<String>, List<String>) -> Unit = { genres, origins, artists ->
            if (!tasteBusy) {
                tasteScope.launch {
                    tasteBusy = true
                    tasteError = null
                    try {
                        viewModel.saveTasteProfile(genres, origins, artists)
                    } catch (failure: Exception) {
                        tasteError = failure.message ?: "Could not save your taste."
                    } finally {
                        tasteBusy = false
                    }
                }
            }
        }
        TastePickerDialog(
            profile = taste,
            onboarding = true,
            busy = tasteBusy,
            error = tasteError,
            onSave = saveTaste,
            onSkip = { saveTaste(emptyList(), emptyList(), emptyList()) },
        )
    }
}

private fun smartPlaylistIcon(id: String): ImageVector = when (id) {
    "recently-added" -> Icons.Default.AutoAwesome
    "recently-played" -> Icons.Default.Schedule
    "on-repeat" -> Icons.Default.Repeat
    "forgotten-favourites" -> Icons.Default.Favorite
    "top-rated" -> Icons.Default.Star
    "never-played" -> Icons.Default.VisibilityOff
    "custom" -> Icons.Default.AutoAwesome
    else -> Icons.Default.QueueMusic
}

private fun greetingFor(): String {
    val hour = Calendar.getInstance().get(Calendar.HOUR_OF_DAY)
    return when {
        hour < 5 -> "Good night"
        hour < 12 -> "Good morning"
        hour < 18 -> "Good afternoon"
        else -> "Good evening"
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun HomeScreen(viewModel: JestyViewModel, onOpenProfile: () -> Unit) {
    var refreshing by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    var showReleases by remember { mutableStateOf(false) }
    var showParty by remember { mutableStateOf(false) }
    var showFilters by remember { mutableStateOf(false) }
    var selectedAlbum by remember { mutableStateOf<AlbumRecommendation?>(null) }
    var selectedProfile by remember { mutableStateOf<UserSearchResult?>(null) }
    var selectedArtist by remember { mutableStateOf<String?>(null) }
    var query by remember { mutableStateOf("") }
    var searchResults by remember { mutableStateOf(UnifiedSearchResponse()) }
    var searchSettledQuery by remember { mutableStateOf("") }
    var openedPlaylist by remember { mutableStateOf<PlaylistSummary?>(null) }
    var openedSmart by remember { mutableStateOf<SmartPlaylistSummary?>(null) }
    openedPlaylist?.let { playlist ->
        PlaylistDetailScreen(viewModel, summary = playlist, smart = null) { openedPlaylist = null }
        return
    }
    openedSmart?.let { smart ->
        PlaylistDetailScreen(viewModel, summary = null, smart = smart) { openedSmart = null }
        return
    }
    LaunchedEffect(Unit) {
        if (viewModel.home == null) viewModel.loadHome()
        if (viewModel.releases.isEmpty()) viewModel.loadReleases()
        if (viewModel.playlists.isEmpty() && viewModel.smartPlaylists.isEmpty()) {
            viewModel.refreshPlaylistsNow()
        }
    }
    LaunchedEffect(query, viewModel.libraryPaged, viewModel.libraryMeta?.libraryVersion) {
        val trimmed = query.trim()
        if (trimmed.isEmpty()) {
            searchResults = UnifiedSearchResponse()
            searchSettledQuery = ""
            return@LaunchedEffect
        }
        // Full-mode songs are filtered locally and the server returns no
        // suggestions below two characters, so skip the request entirely.
        if (!viewModel.libraryPaged && trimmed.length < 2) {
            searchResults = UnifiedSearchResponse()
            searchSettledQuery = trimmed
            return@LaunchedEffect
        }
        val limit = if (viewModel.libraryPaged) SEARCH_MAX_LIMIT else null
        val cached = viewModel.cachedSearch(trimmed, limit)
        if (cached != null) {
            searchResults = cached
            searchSettledQuery = trimmed
            return@LaunchedEffect
        }
        if (isQueryPrefix(searchSettledQuery, trimmed) && !searchResults.isEmpty) {
            searchResults = narrowSearchResults(searchResults, trimmed)
        }
        delay(SEARCH_DEBOUNCE_MS)
        val response = try {
            viewModel.searchLibrary(trimmed, limit)
        } catch (failure: CancellationException) {
            throw failure
        } catch (_: Exception) {
            null
        }
        if (response != null) searchResults = response
        searchSettledQuery = trimmed
    }
    val home = viewModel.home
    PullToRefreshBox(
        isRefreshing = refreshing,
        onRefresh = {
            refreshing = true
            scope.launch {
                viewModel.refreshHomeNow()
                viewModel.refreshPlaylistsNow()
                refreshing = false
            }
        },
        modifier = Modifier.fillMaxSize(),
    ) {
    Column(
        modifier = Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState()),
    ) {
        JestyTopBar(
            title = greetingFor(),
            subtitle = viewModel.tokens?.username ?: "",
            actions = {
                IconButton(onClick = {
                    viewModel.markReleasesSeen()
                    showReleases = true
                }) {
                    Box {
                        Icon(Icons.Default.Notifications, "New releases", tint = JestyColors.Text)
                        val unread = viewModel.unreadReleaseCount()
                        if (unread > 0) {
                            Text(
                                text = if (unread > 9) "9+" else unread.toString(),
                                color = Color.White,
                                fontSize = 8.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier
                                    .align(Alignment.TopEnd)
                                    .clip(CircleShape)
                                    .background(JestyColors.Accent)
                                    .padding(horizontal = 3.dp),
                            )
                        }
                    }
                }
                IconButton(onClick = { showParty = true }) {
                    Icon(
                        Icons.Default.Groups,
                        "Listening party",
                        tint = if (viewModel.party.isActive) JestyColors.Accent else JestyColors.Text,
                    )
                }
                IconButton(onClick = { showFilters = true }) {
                    Box {
                        Icon(
                            Icons.Default.Tune,
                            "Filters",
                            tint = if (viewModel.homeFilters.activeCount > 0) JestyColors.Accent else JestyColors.Text,
                        )
                        if (viewModel.homeFilters.activeCount > 0) {
                            Text(
                                text = viewModel.homeFilters.activeCount.toString(),
                                color = Color.White,
                                fontSize = 8.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier
                                    .align(Alignment.TopEnd)
                                    .clip(CircleShape)
                                    .background(JestyColors.Accent)
                                    .padding(horizontal = 3.dp),
                            )
                        }
                    }
                }
                IconButton(onClick = { viewModel.loadHome(fresh = true) }) {
                    Icon(Icons.Default.Refresh, "Refresh picks", tint = JestyColors.Text)
                }
                IconButton(onClick = onOpenProfile) {
                    UserAvatar(
                        viewModel = viewModel,
                        userId = viewModel.tokens?.userId,
                        hasAvatar = viewModel.accountProfile?.hasAvatar == true,
                        size = 36.dp,
                        contentDescription = "Open profile",
                    )
                }
            },
        )
        OutlinedTextField(
            value = query,
            onValueChange = { query = it },
            modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
            placeholder = { Text("Songs, artists, albums, people") },
            leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
            singleLine = true,
        )
        ErrorNote(viewModel.homeError)
        NoticeNote(viewModel.actionNotice)
        ErrorNote(viewModel.actionError)
        if (query.isBlank()) {
            if (viewModel.homeLoading && home == null) {
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(32.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    CircularProgressIndicator(color = JestyColors.Accent)
                }
            }
            if (home != null) {
                if (home.dailyMixes.isNotEmpty()) {
                    SectionTitle("Daily mixes")
                    LazyRow(
                        modifier = Modifier.fillMaxWidth(),
                        contentPadding = PaddingValues(horizontal = 16.dp),
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        items(home.dailyMixes, key = { "home-mix-${it.id}" }) { mix ->
                            Column(
                                modifier = Modifier
                                    .width(126.dp)
                                    .clickable {
                                        selectedAlbum = AlbumRecommendation(
                                            album = mix.title,
                                            artist = mix.subtitle,
                                            coverSongId = mix.songs.firstOrNull()?.id ?: "",
                                            songs = mix.songs,
                                            fromMix = true,
                                        )
                                    },
                            ) {
                                val cover = mix.songs.firstOrNull()
                                if (cover != null) {
                                    Artwork(cover, viewModel, 126.dp)
                                } else {
                                    Box(
                                        modifier = Modifier
                                            .size(126.dp)
                                            .clip(RoundedCornerShape(12.dp))
                                            .background(JestyColors.SurfaceElevated),
                                        contentAlignment = Alignment.Center,
                                    ) {
                                        Icon(
                                            Icons.Default.AutoAwesome,
                                            contentDescription = null,
                                            tint = JestyColors.Accent,
                                            modifier = Modifier.size(34.dp),
                                        )
                                    }
                                }
                                Spacer(Modifier.height(6.dp))
                                Text(
                                    mix.title,
                                    color = JestyColors.Text,
                                    fontWeight = FontWeight.SemiBold,
                                    fontSize = 12.sp,
                                    maxLines = 2,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                Text(
                                    "${mix.songs.size} songs · ${mix.subtitle}",
                                    color = JestyColors.Secondary,
                                    fontSize = 11.sp,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                        }
                    }
                }
                if (home.recommendedAlbums.isNotEmpty()) {
                    SectionTitle("Albums for you")
                    LazyRow(
                        modifier = Modifier.fillMaxWidth(),
                        contentPadding = PaddingValues(horizontal = 16.dp),
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        items(home.recommendedAlbums, key = { "${it.album}|${it.artist}" }) { album ->
                            Column(
                                modifier = Modifier
                                    .width(126.dp)
                                    .clickable { selectedAlbum = album },
                            ) {
                                val cover = album.songs.firstOrNull { it.id == album.coverSongId }
                                    ?: album.songs.firstOrNull()
                                if (cover != null) {
                                    Artwork(cover, viewModel, 126.dp)
                                } else {
                                    Box(
                                        modifier = Modifier
                                            .size(126.dp)
                                            .clip(RoundedCornerShape(12.dp))
                                            .background(JestyColors.SurfaceElevated),
                                        contentAlignment = Alignment.Center,
                                    ) {
                                        Text("♪", color = JestyColors.Muted, fontSize = 32.sp)
                                    }
                                }
                                Text(
                                    album.album,
                                    color = JestyColors.Text,
                                    fontWeight = FontWeight.SemiBold,
                                    fontSize = 12.sp,
                                    maxLines = 2,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                Text(
                                    album.artist ?: "Unknown artist",
                                    color = JestyColors.Secondary,
                                    fontSize = 11.sp,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                        }
                    }
                }
                if (home.recommended.isNotEmpty()) {
                    SectionTitle("Recommended for you")
                    val queue = home.recommended.map { it.song }
                    home.recommended.forEachIndexed { index, recommendation ->
                        SongRow(
                            song = recommendation.song,
                            viewModel = viewModel,
                            isCurrent = viewModel.player.currentSong?.id == recommendation.song.id,
                            reason = recommendation.reason,
                            onPlay = { viewModel.player.play(recommendation.song, queue, index, recommendation.reason) },
                            onPlayNext = { viewModel.player.playNext(recommendation.song) },
                            onAddToQueue = { viewModel.player.addToQueue(recommendation.song) },
                            onFeedback = { song, kind -> viewModel.sendRecommendationFeedback(song, kind) },
                        )
                    }
                }
                if (!home.community.isNullOrEmpty()) {
                    SectionTitle("Listeners like you")
                    val community = home.community.orEmpty()
                    val queue = community.map { it.song }
                    community.forEachIndexed { index, recommendation ->
                        SongRow(
                            song = recommendation.song,
                            viewModel = viewModel,
                            isCurrent = viewModel.player.currentSong?.id == recommendation.song.id,
                            reason = recommendation.reason,
                            onPlay = { viewModel.player.play(recommendation.song, queue, index, recommendation.reason) },
                            onPlayNext = { viewModel.player.playNext(recommendation.song) },
                            onAddToQueue = { viewModel.player.addToQueue(recommendation.song) },
                            onFeedback = { song, kind -> viewModel.sendRecommendationFeedback(song, kind) },
                        )
                    }
                }
                if (home.recentlyPlayed.isNotEmpty()) {
                    SectionTitle("Recently played")
                    val recent = home.recentlyPlayed
                    recent.forEachIndexed { index, song ->
                        SongRow(
                            song = song,
                            viewModel = viewModel,
                            isCurrent = viewModel.player.currentSong?.id == song.id,
                            onPlay = { viewModel.player.play(song, recent, index) },
                            onPlayNext = { viewModel.player.playNext(song) },
                            onAddToQueue = { viewModel.player.addToQueue(song) },
                        )
                    }
                }
                if (home.recommended.isEmpty() && home.recentlyPlayed.isEmpty() && home.recommendedAlbums.isEmpty()) {
                    Text(
                        text = "Nothing to recommend yet. Play or like a few songs first.",
                        color = JestyColors.Secondary,
                        fontSize = 13.sp,
                        modifier = Modifier.padding(16.dp),
                    )
                }
            }
            if (viewModel.playlists.isNotEmpty()) {
                SectionTitle("Your playlists")
                LazyRow(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(horizontal = 16.dp),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    items(viewModel.playlists, key = { "home-playlist-${it.id}" }) { playlist ->
                        Column(
                            modifier = Modifier
                                .width(126.dp)
                                .clickable { openedPlaylist = playlist },
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(126.dp)
                                    .clip(RoundedCornerShape(12.dp))
                                    .background(JestyColors.SurfaceElevated),
                                contentAlignment = Alignment.Center,
                            ) {
                                val token = viewModel.tokens?.accessToken
                                if (token != null && playlist.hasCover) {
                                    AsyncImage(
                                        model = ImageRequest.Builder(LocalContext.current)
                                            .data(viewModel.playlistCoverUrl(playlist.id))
                                            .addHeader("Authorization", "Bearer $token")
                                            .crossfade(true)
                                            .build(),
                                        contentDescription = playlist.name,
                                        contentScale = ContentScale.Crop,
                                        modifier = Modifier.fillMaxSize(),
                                    )
                                } else {
                                    Icon(
                                        Icons.Default.QueueMusic,
                                        contentDescription = null,
                                        tint = JestyColors.Muted,
                                        modifier = Modifier.size(36.dp),
                                    )
                                }
                            }
                            Spacer(Modifier.height(6.dp))
                            Text(
                                playlist.name,
                                color = JestyColors.Text,
                                fontWeight = FontWeight.SemiBold,
                                fontSize = 12.sp,
                                maxLines = 2,
                                overflow = TextOverflow.Ellipsis,
                            )
                            Text(
                                if (playlist.isShared == true) "Shared by ${playlist.ownerUsername ?: "another user"}" else "${playlist.songCount} songs",
                                color = if (playlist.isShared == true) JestyColors.Accent else JestyColors.Secondary,
                                fontSize = 11.sp,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                }
            }
            val smartShelves = viewModel.smartPlaylists.filter { it.songCount > 0 }
            if (smartShelves.isNotEmpty()) {
                SectionTitle("Smart playlists")
                LazyRow(
                    modifier = Modifier.fillMaxWidth(),
                    contentPadding = PaddingValues(horizontal = 16.dp),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    items(smartShelves, key = { "home-smart-${it.id}" }) { smart ->
                        Column(
                            modifier = Modifier
                                .width(126.dp)
                                .clickable { openedSmart = smart },
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(126.dp)
                                    .clip(RoundedCornerShape(12.dp))
                                    .background(JestyColors.SurfaceElevated),
                                contentAlignment = Alignment.Center,
                            ) {
                                Icon(
                                    smartPlaylistIcon(if (smart.custom) "custom" else smart.id),
                                    contentDescription = null,
                                    tint = JestyColors.Accent,
                                    modifier = Modifier.size(38.dp),
                                )
                            }
                            Spacer(Modifier.height(6.dp))
                            Text(
                                smart.name,
                                color = JestyColors.Text,
                                fontWeight = FontWeight.SemiBold,
                                fontSize = 12.sp,
                                maxLines = 2,
                                overflow = TextOverflow.Ellipsis,
                            )
                            Text(
                                "${smart.songCount} songs",
                                color = JestyColors.Secondary,
                                fontSize = 11.sp,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                }
            }
        } else {
            val searchQuery = remember(query) { prepareSearchQuery(query) }
            val songEntries = remember(viewModel.songs, viewModel.libraryPaged) {
                if (viewModel.libraryPaged) emptyList() else buildSongSearchIndex(viewModel.songs)
            }
            val localSongResults = remember(songEntries, searchQuery) {
                if (searchQuery.isEmpty) {
                    emptyList()
                } else {
                    songEntries.asSequence()
                        .map { entry -> entry to scoreSongSearch(entry, searchQuery) }
                        .filter { it.second > 0 }
                        .sortedWith(
                            compareByDescending<Pair<SongSearchEntry, Int>> { it.second }
                                .thenByDescending { it.first.song.externalPopularity ?: -1 }
                                .thenBy { it.first.titleKey },
                        )
                        .take(20)
                        .map { it.first.song }
                        .toList()
                }
            }
            val songResults = if (viewModel.libraryPaged) searchResults.songs.take(20) else localSongResults
            val accountResults = searchResults.accounts
            val artistResults = searchResults.artists
            if (accountResults.isNotEmpty()) {
                SectionTitle("People")
                accountResults.forEach { user ->
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable {
                                query = ""
                                selectedProfile = user
                            }
                            .padding(horizontal = 16.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        UserAvatar(
                            viewModel = viewModel,
                            userId = user.userId,
                            hasAvatar = user.hasAvatar,
                            size = 40.dp,
                            isOnline = user.isOnline,
                            contentDescription = user.username,
                        )
                        Spacer(Modifier.width(10.dp))
                        Column(Modifier.weight(1f)) {
                            Text(user.username, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                            Text(if (user.role == "admin") "Administrator" else "Account", color = JestyColors.Secondary, fontSize = 11.sp)
                        }
                        if (user.isOnline) {
                            Box(Modifier.size(7.dp).clip(CircleShape).background(JestyColors.Accent))
                        }
                    }
                }
            }
            if (artistResults.isNotEmpty()) {
                SectionTitle("Artists")
                artistResults.forEach { artist ->
                    val meta = buildString {
                        append("Artist · ${artist.songCount} ${if (artist.songCount == 1) "song" else "songs"}")
                        artist.popularity.compactPopularity()?.let { append(" · $it") }
                    }
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable {
                                query = ""
                                selectedArtist = artist.name
                            }
                            .padding(horizontal = 16.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        ArtistSearchArtwork(artist)
                        Spacer(Modifier.width(10.dp))
                        Column(Modifier.weight(1f)) {
                            Text(artist.name, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                            Text(
                                meta,
                                color = JestyColors.Secondary,
                                fontSize = 11.sp,
                            )
                        }
                    }
                }
            }
            if (songResults.isNotEmpty()) {
                SectionTitle("Songs")
                songResults.forEach { song ->
                    SongRow(
                        song = song,
                        viewModel = viewModel,
                        isCurrent = viewModel.player.currentSong?.id == song.id,
                        // Only the picked song is queued, so the radio continues
                        // with recommendations instead of the other search matches.
                        onPlay = { viewModel.player.play(song, listOf(song), 0) },
                        onPlayNext = { viewModel.player.playNext(song) },
                        onAddToQueue = { viewModel.player.addToQueue(song) },
                    )
                }
            }
            if (searchSettledQuery == query.trim() &&
                songResults.isEmpty() && accountResults.isEmpty() && artistResults.isEmpty()
            ) {
                Text(
                    "No matches.",
                    color = JestyColors.Secondary,
                    fontSize = 13.sp,
                    modifier = Modifier.padding(16.dp),
                )
            }
        }
        Spacer(Modifier.height(20.dp))
    }
    }
    if (showReleases) ReleasesDialog(viewModel) { showReleases = false }
    if (showParty) PartyDialog(viewModel) { showParty = false }
    if (showFilters) {
        HomeFiltersDialog(
            filters = viewModel.homeFilters,
            genres = home?.genres.orEmpty(),
            origins = home?.origins.orEmpty(),
            originLabels = home?.originLabels.orEmpty(),
            onApply = { viewModel.updateHomeFilters(it) },
            onDismiss = { showFilters = false },
        )
    }
    selectedAlbum?.let { album -> AlbumDetailDialog(viewModel, album) { selectedAlbum = null } }
    selectedArtist?.let { artist -> ArtistDialog(viewModel, artist) { selectedArtist = null } }
    selectedProfile?.let { user ->
        PublicProfileDialog(
            viewModel = viewModel,
            userId = user.userId,
            username = user.username,
            role = user.role,
            hasAvatar = user.hasAvatar,
            isOnline = user.isOnline,
        ) { selectedProfile = null }
    }
}

@Composable
private fun RecommendationRow(
    recommendation: Recommendation,
    viewModel: JestyViewModel,
    isCurrent: Boolean,
    onPlay: () -> Unit,
) {
    val song = recommendation.song
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clickable(onClick = onPlay)
            .padding(horizontal = 16.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Artwork(song, viewModel, 52.dp)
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
                text = song.artist ?: "Unknown artist",
                color = JestyColors.Secondary,
                fontSize = 12.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            if (recommendation.reason.isNotBlank()) {
                Text(
                    text = recommendation.reason,
                    color = JestyColors.Muted,
                    fontSize = 11.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
        IconButton(onClick = { viewModel.toggleLike(song) }) {
            val liked = song.id in viewModel.likedIds
            Icon(
                imageVector = if (liked) Icons.Default.Favorite else Icons.Default.FavoriteBorder,
                contentDescription = "Like",
                tint = if (liked) JestyColors.Accent else JestyColors.Secondary,
                modifier = Modifier.size(18.dp),
            )
        }
    }
}

private enum class LibrarySortField(val label: String, val apiKey: String) {
    Title("Title", "title"),
    Artist("Artist", "artist"),
    Album("Album", "album"),
    Added("Added", "added"),
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun LibraryScreen(viewModel: JestyViewModel, onOpenProfile: () -> Unit = {}) {
    var refreshing by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    var query by remember { mutableStateOf("") }
    var showLikedOnly by remember { mutableStateOf(false) }
    var sortField by remember { mutableStateOf(LibrarySortField.Title) }
    var sortAscending by remember { mutableStateOf(true) }
    var sortMenuOpen by remember { mutableStateOf(false) }
    val listState = rememberLazyListState()
    val pagedMode = viewModel.libraryPaged
    var pagedSongs by remember { mutableStateOf<List<Song>>(emptyList()) }
    var pagedTotal by remember { mutableIntStateOf(0) }
    var pagedHasMore by remember { mutableStateOf(false) }
    var pagedLoading by remember { mutableStateOf(false) }
    var pagedError by remember { mutableStateOf<String?>(null) }
    var pagedPage by remember { mutableIntStateOf(1) }
    var pagedQuery by remember { mutableStateOf("") }
    var pagedReloadNonce by remember { mutableIntStateOf(0) }
    var searchResults by remember { mutableStateOf(UnifiedSearchResponse()) }
    var searchResultsLikedOnly by remember { mutableStateOf(false) }
    var searchSettledQuery by remember { mutableStateOf("") }
    var searchSettledLikedOnly by remember { mutableStateOf(false) }
    var searchError by remember { mutableStateOf<String?>(null) }
    var searchPrimed by remember { mutableStateOf(false) }
    var selectedProfile by remember { mutableStateOf<UserSearchResult?>(null) }
    var selectedArtist by remember { mutableStateOf<String?>(null) }
    var pendingDelete by remember { mutableStateOf<Song?>(null) }
    val isAdmin = viewModel.tokens?.role == "admin"
    val pagedSeq = remember { AtomicLong() }
    val likedKey = if (showLikedOnly) viewModel.likedIds else emptySet()
    val searchTrimmed = query.trim()
    val searchActive = pagedMode && searchTrimmed.isNotEmpty()
    var lastSearchReloadNonce by remember { mutableIntStateOf(pagedReloadNonce) }

    LaunchedEffect(
        query,
        pagedMode,
        showLikedOnly,
        likedKey,
        viewModel.libraryMeta?.libraryVersion,
        pagedReloadNonce,
    ) {
        // A manual refresh (pull-to-refresh, refresh button, delete) has to
        // refetch even when the library version did not change.
        if (lastSearchReloadNonce != pagedReloadNonce) {
            lastSearchReloadNonce = pagedReloadNonce
            viewModel.invalidateSearchCache()
        }
        val trimmed = query.trim()
        if (trimmed.isEmpty()) {
            searchResults = UnifiedSearchResponse()
            searchResultsLikedOnly = false
            searchSettledQuery = ""
            searchSettledLikedOnly = false
            searchError = null
            searchPrimed = false
            return@LaunchedEffect
        }
        // Full-mode songs are filtered locally and the server returns no
        // suggestions below two characters, so skip the request entirely.
        if (!pagedMode && trimmed.length < 2) {
            searchResults = UnifiedSearchResponse()
            searchResultsLikedOnly = showLikedOnly
            searchSettledQuery = trimmed
            searchSettledLikedOnly = showLikedOnly
            searchError = null
            searchPrimed = true
            return@LaunchedEffect
        }
        pagedError = null
        searchError = null
        val limit = if (pagedMode) SEARCH_MAX_LIMIT else null
        val cached = viewModel.cachedSearch(trimmed, limit, showLikedOnly)
        if (cached != null) {
            searchResults = cached
            searchResultsLikedOnly = showLikedOnly
            searchSettledQuery = trimmed
            searchSettledLikedOnly = showLikedOnly
            searchPrimed = true
            return@LaunchedEffect
        }
        if (searchResultsLikedOnly == showLikedOnly &&
            isQueryPrefix(searchSettledQuery, trimmed) &&
            !searchResults.isEmpty
        ) {
            searchResults = narrowSearchResults(searchResults, trimmed)
            searchSettledQuery = trimmed
            searchSettledLikedOnly = showLikedOnly
            searchPrimed = true
        }
        delay(SEARCH_DEBOUNCE_MS)
        val response = try {
            viewModel.searchLibrary(trimmed, limit = limit, likedOnly = showLikedOnly)
        } catch (failure: CancellationException) {
            throw failure
        } catch (failure: Exception) {
            if (pagedMode) {
                searchError = failure.message ?: "Could not search the library."
            }
            null
        }
        if (response != null) {
            searchResults = response
            searchResultsLikedOnly = showLikedOnly
            searchPrimed = true
        }
        if (pagedMode) {
            // A failed first search still settles into search mode with the
            // error shown instead of falling back to the browse list.
            searchPrimed = true
        }
        searchSettledQuery = trimmed
        searchSettledLikedOnly = showLikedOnly
    }

    LaunchedEffect(query) {
        if (query.isNotBlank()) delay(SEARCH_DEBOUNCE_MS)
        pagedQuery = query
    }

    LaunchedEffect(
        pagedMode,
        pagedQuery,
        sortField,
        sortAscending,
        showLikedOnly,
        likedKey,
        viewModel.libraryMeta?.libraryVersion,
        pagedReloadNonce,
    ) {
        if (!pagedMode) return@LaunchedEffect
        // Paged search results come from /api/search, not the paged songs list.
        if (pagedQuery.isNotBlank() || searchActive) return@LaunchedEffect
        val seq = pagedSeq.incrementAndGet()
        pagedLoading = true
        pagedError = null
        pagedPage = 1
        try {
            val result = viewModel.fetchSongsPage(
                query = pagedQuery,
                page = 1,
                pageSize = 60,
                sort = sortField.apiKey,
                direction = if (sortAscending) "asc" else "desc",
                likedOnly = showLikedOnly,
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
        if (!pagedMode || searchActive || pagedLoading || !pagedHasMore) return
        val seq = pagedSeq.get()
        scope.launch {
            pagedLoading = true
            pagedError = null
            try {
                val next = viewModel.fetchSongsPage(
                    query = pagedQuery,
                    page = pagedPage + 1,
                    pageSize = 60,
                    sort = sortField.apiKey,
                    direction = if (sortAscending) "asc" else "desc",
                    likedOnly = showLikedOnly,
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

    val searchEntries = remember(viewModel.songs, pagedMode) {
        if (pagedMode) emptyList() else buildSongSearchIndex(viewModel.songs)
    }
    val likedIds = viewModel.likedIds
    val searchQuery = remember(query) { prepareSearchQuery(query) }
    val filtered = remember(searchEntries, likedIds, searchQuery, showLikedOnly, sortField, sortAscending, pagedMode) {
        if (pagedMode) {
            emptyList()
        } else {
            val matches: List<SongSearchEntry> = if (searchQuery.isEmpty) {
                if (showLikedOnly) searchEntries.filter { it.song.id in likedIds } else searchEntries
            } else {
                searchEntries.asSequence()
                    .filter { !showLikedOnly || it.song.id in likedIds }
                    .map { entry -> entry to scoreSongSearch(entry, searchQuery) }
                    .filter { it.second > 0 }
                    .sortedWith(
                        compareByDescending<Pair<SongSearchEntry, Int>> { it.second }
                            .thenByDescending { it.first.song.externalPopularity ?: -1 }
                            .thenBy { it.first.titleKey },
                    )
                    .take(20)
                    .map { it.first }
                    .toList()
            }
            if (searchQuery.isEmpty && sortField == LibrarySortField.Title && sortAscending) {
                // The library list is already kept sorted by title.
                matches.map { it.song }
            } else if (!searchQuery.isEmpty) {
                matches.map { it.song }
            } else {
                val comparator = Comparator<SongSearchEntry> { left, right ->
                    val primary = when (sortField) {
                        LibrarySortField.Title -> left.titleKey.compareTo(right.titleKey)
                        LibrarySortField.Artist -> left.artistKey.compareTo(right.artistKey)
                        LibrarySortField.Album -> left.albumKey.compareTo(right.albumKey)
                        LibrarySortField.Added -> left.song.indexedAt.compareTo(right.song.indexedAt)
                    }
                    val ordered = if (primary != 0) primary else left.titleKey.compareTo(right.titleKey)
                    if (sortAscending) ordered else -ordered
                }
                matches.sortedWith(comparator).map { it.song }
            }
        }
    }
    val searchMode = searchActive && searchPrimed
    // Results fetched under the other liked mode must not show as song rows.
    val searchModeMatches = searchResultsLikedOnly == showLikedOnly
    val displayed = when {
        !pagedMode -> filtered
        searchMode && searchModeMatches -> searchResults.songs
        searchMode -> emptyList()
        else -> pagedSongs
    }
    val totalCount = when {
        !pagedMode -> filtered.size
        searchMode && searchModeMatches -> searchResults.songs.size
        searchMode -> 0
        else -> pagedTotal
    }
    val searchSettled = searchTrimmed.isEmpty() ||
        (searchSettledQuery == searchTrimmed && searchSettledLikedOnly == showLikedOnly)
    val accountResults = if (searchTrimmed.isNotEmpty()) searchResults.accounts else emptyList()
    val artistResults = if (searchTrimmed.isNotEmpty()) searchResults.artists else emptyList()
    val shouldLoadMore by remember {
        derivedStateOf {
            val info = listState.layoutInfo
            val last = info.visibleItemsInfo.lastOrNull()?.index ?: -1
            info.totalItemsCount > 0 && last >= info.totalItemsCount - 4
        }
    }
    LaunchedEffect(shouldLoadMore, pagedMode, pagedHasMore, pagedLoading, pagedError, searchActive) {
        if (pagedMode && !searchActive && shouldLoadMore && pagedHasMore && !pagedLoading && pagedError == null) {
            loadMorePaged()
        }
    }
    PullToRefreshBox(
        isRefreshing = refreshing,
        onRefresh = {
            refreshing = true
            scope.launch {
                viewModel.refreshLibraryNow()
                pagedReloadNonce += 1
                refreshing = false
            }
        },
        modifier = Modifier.fillMaxSize(),
    ) {
    Column(Modifier.fillMaxSize()) {
        JestyTopBar(title = "Library", subtitle = "$totalCount song${if (totalCount == 1) "" else "s"}") {
            IconButton(onClick = { showLikedOnly = !showLikedOnly }) {
                Icon(
                    if (showLikedOnly) Icons.Default.Favorite else Icons.Default.FavoriteBorder,
                    if (showLikedOnly) "Show all songs" else "Show liked songs",
                    tint = if (showLikedOnly) JestyColors.Accent else JestyColors.Text,
                )
            }
            Box {
                IconButton(onClick = { sortMenuOpen = true }) {
                    Icon(Icons.Default.Sort, "Sort library", tint = JestyColors.Text)
                }
                DropdownMenu(
                    expanded = sortMenuOpen,
                    onDismissRequest = { sortMenuOpen = false },
                    containerColor = JestyColors.SurfaceElevated,
                ) {
                    LibrarySortField.entries.forEach { field ->
                        DropdownMenuItem(
                            text = { Text(field.label, color = if (sortField == field) JestyColors.Accent else JestyColors.Text) },
                            onClick = {
                                sortMenuOpen = false
                                if (sortField == field) sortAscending = !sortAscending else {
                                    sortField = field
                                    sortAscending = true
                                }
                            },
                        )
                    }
                    HorizontalDivider(color = JestyColors.Line)
                    DropdownMenuItem(
                        text = { Text(if (sortAscending) "Descending" else "Ascending", color = JestyColors.Text) },
                        onClick = {
                            sortMenuOpen = false
                            sortAscending = !sortAscending
                        },
                    )
                }
            }
            IconButton(onClick = {
                viewModel.refreshLibrary()
                pagedReloadNonce += 1
            }) {
                Icon(Icons.Default.Refresh, "Refresh library", tint = JestyColors.Text)
            }
            IconButton(onClick = onOpenProfile) {
                UserAvatar(
                    viewModel = viewModel,
                    userId = viewModel.tokens?.userId,
                    hasAvatar = viewModel.accountProfile?.hasAvatar == true,
                    size = 36.dp,
                    contentDescription = "Open profile",
                )
            }
        }
        OutlinedTextField(
            value = query,
            onValueChange = { query = it },
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp),
            placeholder = { Text("Songs, artists, albums, people") },
            leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
            singleLine = true,
        )
        ErrorNote(viewModel.libraryError)
        ErrorNote(pagedError)
        ErrorNote(searchError)
        NoticeNote(viewModel.actionNotice)
        ErrorNote(viewModel.actionError)
        if ((viewModel.loadingLibrary && viewModel.songs.isEmpty() && !pagedMode) ||
            (pagedMode && pagedLoading && displayed.isEmpty()) ||
            (pagedMode && searchMode && displayed.isEmpty() && !searchSettled && searchError == null)
        ) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                CircularProgressIndicator(color = JestyColors.Accent)
            }
        } else {
            LazyColumn(Modifier.fillMaxSize(), state = listState) {
                if (accountResults.isNotEmpty()) {
                    item { SectionTitle("People") }
                    items(accountResults, key = { "user-${it.userId}" }) { user ->
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable {
                                    query = ""
                                    selectedProfile = user
                                }
                                .padding(horizontal = 16.dp, vertical = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            UserAvatar(
                                viewModel = viewModel,
                                userId = user.userId,
                                hasAvatar = user.hasAvatar,
                                size = 40.dp,
                                isOnline = user.isOnline,
                                contentDescription = user.username,
                            )
                            Spacer(Modifier.width(10.dp))
                            Column(Modifier.weight(1f)) {
                                Text(user.username, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                                Text(if (user.role == "admin") "Administrator" else "Account", color = JestyColors.Secondary, fontSize = 11.sp)
                            }
                            if (user.isOnline) {
                                Box(Modifier.size(7.dp).clip(CircleShape).background(JestyColors.Accent))
                            }
                        }
                    }
                }
                if (artistResults.isNotEmpty()) {
                    item { SectionTitle("Artists") }
                    items(artistResults, key = { "artist-${it.name}" }) { artist ->
                        val meta = buildString {
                            append("Artist · ${artist.songCount} ${if (artist.songCount == 1) "song" else "songs"}")
                            artist.popularity.compactPopularity()?.let { append(" · $it") }
                        }
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable {
                                    query = ""
                                    selectedArtist = artist.name
                                }
                                .padding(horizontal = 16.dp, vertical = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            ArtistSearchArtwork(artist)
                            Spacer(Modifier.width(10.dp))
                            Column(Modifier.weight(1f)) {
                                Text(artist.name, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                                Text(
                                    meta,
                                    color = JestyColors.Secondary,
                                    fontSize = 11.sp,
                                )
                            }
                        }
                    }
                }
                if (displayed.isEmpty()) {
                    if (accountResults.isEmpty() && artistResults.isEmpty()) {
                        if (searchSettled && searchError == null) {
                            item {
                                Text(
                                    text = if (showLikedOnly) "No liked songs yet" else "No matching songs",
                                    color = JestyColors.Secondary,
                                    fontSize = 13.sp,
                                    modifier = Modifier.padding(16.dp),
                                )
                            }
                        }
                    }
                } else {
                    item { Spacer(Modifier.height(8.dp)) }
                    itemsIndexed(displayed, key = { index, song -> "$index-${song.id}" }) { _, song ->
                        SongRow(
                            song = song,
                            viewModel = viewModel,
                            isCurrent = viewModel.player.currentSong?.id == song.id,
                            // One song starts the collection lazily: the rest of the
                            // library or liked songs follows the radio tail, so thousands
                            // of rows are never queued at once.
                            onPlay = { viewModel.player.play(song, listOf(song), 0, radioQueue = displayed) },
                            onPlayNext = { viewModel.player.playNext(song) },
                            onAddToQueue = { viewModel.player.addToQueue(song) },
                            onDelete = if (isAdmin) {
                                { pendingDelete = song }
                            } else {
                                null
                            },
                        )
                    }
                    if (pagedMode) {
                        if (searchMode) {
                            if (searchModeMatches && searchResults.hasMoreSongs) {
                                item {
                                    Text(
                                        text = "Showing the best ${displayed.size} matches. Refine your search.",
                                        color = JestyColors.Secondary,
                                        fontSize = 12.sp,
                                        modifier = Modifier.fillMaxWidth().padding(16.dp),
                                    )
                                }
                            }
                        } else if (!searchActive) {
                            item {
                                Box(
                                    modifier = Modifier.fillMaxWidth().padding(16.dp),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    when {
                                        pagedLoading -> CircularProgressIndicator(
                                            color = JestyColors.Accent,
                                            modifier = Modifier.size(22.dp),
                                            strokeWidth = 2.dp,
                                        )
                                        pagedHasMore -> PillButton(
                                            text = "Load more songs",
                                            secondary = true,
                                            onClick = { loadMorePaged() },
                                        )
                                        pagedTotal > 0 -> Text(
                                            "Showing all $pagedTotal songs",
                                            color = JestyColors.Secondary,
                                            fontSize = 12.sp,
                                        )
                                    }
                                }
                            }
                        }
                    }
                    item { Spacer(Modifier.height(16.dp)) }
                }
            }
        }
    }
    }
    selectedArtist?.let { artist -> ArtistDialog(viewModel, artist) { selectedArtist = null } }
    selectedProfile?.let { user ->
        PublicProfileDialog(
            viewModel = viewModel,
            userId = user.userId,
            username = user.username,
            role = user.role,
            hasAvatar = user.hasAvatar,
            isOnline = user.isOnline,
        ) { selectedProfile = null }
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
                        pagedReloadNonce += 1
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

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PlaylistsScreen(viewModel: JestyViewModel, onOpenProfile: () -> Unit = {}) {
    var refreshing by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    var openedPlaylist by remember { mutableStateOf<PlaylistSummary?>(null) }
    var openedSmart by remember { mutableStateOf<SmartPlaylistSummary?>(null) }
    var showCreate by remember { mutableStateOf(false) }
    var showSmartEditor by remember { mutableStateOf(false) }
    var newName by remember { mutableStateOf("") }
    val importPicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) viewModel.importPlaylistFile(uri)
    }
    LaunchedEffect(Unit) { viewModel.loadSharedPlaylists() }

    val openPlaylist = openedPlaylist
    val openSmart = openedSmart
    if (openPlaylist != null) {
        PlaylistDetailScreen(viewModel, summary = openPlaylist, smart = null) { openedPlaylist = null }
        return
    }
    if (openSmart != null) {
        PlaylistDetailScreen(viewModel, summary = null, smart = openSmart) { openedSmart = null }
        return
    }

    PullToRefreshBox(
        isRefreshing = refreshing,
        onRefresh = {
            refreshing = true
            scope.launch {
                viewModel.refreshPlaylistsNow()
                refreshing = false
            }
        },
        modifier = Modifier.fillMaxSize(),
    ) {
    Column(Modifier.fillMaxSize()) {
        JestyTopBar(title = "Playlists", subtitle = "${viewModel.playlists.size} playlists") {
            IconButton(
                enabled = !viewModel.playlistImportBusy,
                onClick = { importPicker.launch(arrayOf("*/*")) },
            ) {
                Icon(Icons.Default.Download, "Import a playlist file", tint = JestyColors.Text)
            }
            IconButton(onClick = { showSmartEditor = true }) {
                Icon(Icons.Default.AutoAwesome, "New smart playlist", tint = JestyColors.Text)
            }
            IconButton(onClick = { showCreate = true }) {
                Icon(Icons.Default.Add, "New playlist", tint = JestyColors.Text)
            }
            IconButton(onClick = onOpenProfile) {
                UserAvatar(
                    viewModel = viewModel,
                    userId = viewModel.tokens?.userId,
                    hasAvatar = viewModel.accountProfile?.hasAvatar == true,
                    size = 36.dp,
                    contentDescription = "Open profile",
                )
            }
        }
        ErrorNote(viewModel.actionError)
        NoticeNote(viewModel.actionNotice)
        LazyColumn(Modifier.fillMaxSize()) {
            item { SectionTitle("Your playlists") }
            if (viewModel.playlists.isEmpty()) {
                item {
                    Text(
                        text = "No playlists yet. Tap + to create one.",
                        color = JestyColors.Secondary,
                        fontSize = 13.sp,
                        modifier = Modifier.padding(16.dp),
                    )
                }
            }
            items(viewModel.playlists, key = { it.id }) { playlist ->
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .clickable { openedPlaylist = playlist }
                        .padding(horizontal = 16.dp, vertical = 8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Box(
                        modifier = Modifier
                            .size(56.dp)
                            .clip(RoundedCornerShape(10.dp))
                            .background(JestyColors.SurfaceElevated),
                        contentAlignment = Alignment.Center,
                    ) {
                        val token = viewModel.tokens?.accessToken
                        if (token != null && playlist.hasCover) {
                            AsyncImage(
                                model = ImageRequest.Builder(LocalContext.current)
                                    .data(viewModel.playlistCoverUrl(playlist.id))
                                    .addHeader("Authorization", "Bearer $token")
                                    .crossfade(true)
                                    .build(),
                                contentDescription = playlist.name,
                                contentScale = ContentScale.Crop,
                                modifier = Modifier.fillMaxSize(),
                            )
                        } else {
                            Icon(Icons.Default.QueueMusic, contentDescription = null, tint = JestyColors.Muted)
                        }
                    }
                    Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f)) {
                        Text(playlist.name, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Text(
                            text = if (playlist.isShared == true) "Shared by ${playlist.ownerUsername ?: "another user"}" else "${playlist.songCount} songs",
                            color = if (playlist.isShared == true) JestyColors.Accent else JestyColors.Secondary,
                            fontSize = 12.sp,
                        )
                    }
                    Icon(Icons.Default.ChevronRight, contentDescription = null, tint = JestyColors.Muted)
                }
            }
            if (viewModel.smartPlaylists.isNotEmpty()) {
                item { SectionTitle("Smart playlists") }
                items(viewModel.smartPlaylists, key = { "smart-${it.id}" }) { smart ->
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable { openedSmart = smart }
                            .padding(horizontal = 16.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Box(
                            modifier = Modifier
                                .size(56.dp)
                                .clip(RoundedCornerShape(10.dp))
                                .background(JestyColors.SurfaceElevated),
                            contentAlignment = Alignment.Center,
                        ) {
                            Icon(smartPlaylistIcon(if (smart.custom) "custom" else smart.id), contentDescription = null, tint = JestyColors.Accent)
                        }
                        Spacer(Modifier.width(12.dp))
                        Column(Modifier.weight(1f)) {
                            Text(smart.name, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text("${smart.songCount} songs", color = JestyColors.Secondary, fontSize = 12.sp)
                        }
                        Icon(Icons.Default.ChevronRight, contentDescription = null, tint = JestyColors.Muted)
                    }
                }
            }
            item { SharedPlaylistsSection(viewModel) }
            item { Spacer(Modifier.height(16.dp)) }
        }
    }
    }

    if (showSmartEditor) {
        SmartPlaylistEditorDialog(
            viewModel = viewModel,
            initial = null,
            onDismiss = { showSmartEditor = false },
            onSaved = { details ->
                showSmartEditor = false
                openedSmart = SmartPlaylistSummary(
                    id = details.id,
                    name = details.name,
                    description = details.description,
                    songCount = details.songs.size,
                    custom = details.custom,
                    rules = details.rules,
                )
            },
        )
    }
    if (showCreate) {
        AlertDialog(
            onDismissRequest = { showCreate = false },
            containerColor = JestyColors.Surface,
            title = { Text("New playlist", color = JestyColors.Text) },
            text = {
                OutlinedTextField(
                    value = newName,
                    onValueChange = { newName = it },
                    label = { Text("Name") },
                    singleLine = true,
                )
            },
            confirmButton = {
                TextButton(onClick = {
                    val name = newName
                    viewModel.createPlaylist(name) { created ->
                        showCreate = false
                        newName = ""
                        if (created != null) openedPlaylist = created
                    }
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
fun PlaylistDetailScreen(
    viewModel: JestyViewModel,
    summary: PlaylistSummary?,
    smart: SmartPlaylistSummary?,
    onBack: () -> Unit,
) {
    var details by remember { mutableStateOf<PlaylistDetails?>(null) }
    var smartDetails by remember { mutableStateOf<SmartPlaylistDetails?>(null) }
    var loading by remember { mutableStateOf(true) }
    var error by remember { mutableStateOf<String?>(null) }
    var showSend by remember { mutableStateOf(false) }
    var showMembers by remember { mutableStateOf(false) }
    var showAddSongs by remember { mutableStateOf(false) }
    var confirmDelete by remember { mutableStateOf(false) }
    var confirmLeave by remember { mutableStateOf(false) }
    var visibilityBusy by remember { mutableStateOf(false) }
    var showSmartEditor by remember { mutableStateOf(false) }
    var reloadNonce by remember { mutableStateOf(0) }
    var query by remember { mutableStateOf("") }
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val coverPicker = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        val id = details?.id ?: summary?.id
        if (uri != null && id != null) {
            // Reload only after the upload finished, so the page does not fetch the old cover.
            viewModel.uploadPlaylistCover(id, uri) { reloadNonce += 1 }
        }
    }
    val exportPicker = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/json")) { uri ->
        val current = details
        if (uri != null && current != null) {
            viewModel.exportPlaylistFile(current, uri)
        }
    }

    LaunchedEffect(summary?.id, smart?.id, reloadNonce) {
        loading = details == null && smartDetails == null
        error = null
        try {
            if (summary != null) details = viewModel.fetchPlaylist(summary.id)
            if (smart != null) smartDetails = viewModel.fetchSmartPlaylist(smart.id)
        } catch (failure: Exception) {
            error = failure.message ?: "Could not load this playlist."
        }
        loading = false
    }
    // A shared playlist can change on another phone while this page stays open.
    LaunchedEffect(summary?.id, smart?.id) {
        if (summary == null && smart == null) return@LaunchedEffect
        while (isActive) {
            delay(15_000)
            try {
                if (summary != null) details = viewModel.fetchPlaylist(summary.id)
                if (smart != null) smartDetails = viewModel.fetchSmartPlaylist(smart.id)
            } catch (_: Exception) {
                // Keep what is on screen; the next tick retries.
            }
        }
    }

    val allSongs = details?.songs ?: smartDetails?.songs ?: emptyList()
    // Smart playlists are computed over the whole library and can hold thousands
    // of songs. Play one track and let the radio fill the rest instead of
    // queueing every match; hand-picked playlists keep their own queue.
    val seedsRadio = summary == null && smart != null
    val searchQuery = remember(query) { prepareSearchQuery(query) }
    val songEntries = remember(allSongs) { buildSongSearchIndex(allSongs) }
    val songs = remember(songEntries, searchQuery) {
        if (searchQuery.isEmpty) {
            allSongs
        } else {
            songEntries.asSequence()
                .map { entry -> entry to scoreSongSearch(entry, searchQuery) }
                .filter { it.second > 0 }
                .sortedWith(
                    compareByDescending<Pair<SongSearchEntry, Int>> { it.second }
                        .thenByDescending { it.first.song.externalPopularity ?: -1 }
                        .thenBy { it.first.titleKey },
                )
                .map { it.first.song }
                .toList()
        }
    }
    val title = details?.name ?: smartDetails?.name ?: summary?.name ?: smart?.name ?: "Playlist"
    val description = smartDetails?.description ?: smart?.description
    val isOwner = details?.isOwner == true || summary?.isOwner == true
    val canEdit = (details?.canEdit == true) || isOwner
    val customSmartSummary: SmartPlaylistSummary? = smartDetails?.takeIf { it.custom }?.let { current ->
        SmartPlaylistSummary(
            id = current.id,
            name = current.name,
            description = current.description,
            songCount = current.songs.size,
            custom = true,
            rules = current.rules,
        )
    } ?: smart?.takeIf { it.custom }
    val isPublic = details?.isPublic ?: summary?.isPublic ?: true
    val playlistId = details?.id ?: summary?.id

    Column(Modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 8.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            IconButton(onClick = onBack) {
                Icon(Icons.AutoMirrored.Filled.ArrowBack, "Back", tint = JestyColors.Text)
            }
            Column(Modifier.weight(1f)) {
                Text(title, color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                val subtitleParts = buildList {
                    if (summary?.isShared == true) {
                        add("Shared by ${details?.ownerUsername ?: summary.ownerUsername ?: "another user"}")
                    }
                    add("${allSongs.size} song${if (allSongs.size == 1) "" else "s"}")
                    if (summary != null && viewModel.offline.isDownloaded(summary.id)) add("Downloaded")
                    if (isOwner && !isPublic) add("Private")
                }
                Text(subtitleParts.joinToString(" · "), color = JestyColors.Secondary, fontSize = 12.sp)
            }
            if (summary != null && details != null) {
                IconButton(onClick = { showAddSongs = true }) {
                    Icon(Icons.Default.Add, "Add songs", tint = JestyColors.Text)
                }
                if (isOwner) {
                    IconButton(
                        enabled = !visibilityBusy,
                        onClick = {
                            val id = playlistId ?: return@IconButton
                            visibilityBusy = true
                            scope.launch {
                                try {
                                    viewModel.setPlaylistVisibility(id, !isPublic)
                                    reloadNonce += 1
                                } catch (failure: Exception) {
                                    error = failure.message ?: "Could not change visibility."
                                } finally {
                                    visibilityBusy = false
                                }
                            }
                        },
                    ) {
                        Icon(
                            if (isPublic) Icons.Default.Public else Icons.Default.Lock,
                            if (isPublic) "Make private" else "Make public",
                            tint = JestyColors.Text,
                        )
                    }
                    IconButton(onClick = { showMembers = true }) {
                        Icon(Icons.Default.People, "People", tint = JestyColors.Text)
                    }
                    IconButton(onClick = { confirmDelete = true }) {
                        Icon(Icons.Default.Delete, "Delete playlist", tint = JestyColors.Text)
                    }
                } else {
                    IconButton(onClick = { confirmLeave = true }) {
                        Icon(Icons.Default.ExitToApp, "Leave playlist", tint = JestyColors.Text)
                    }
                }
            }
        }
        if (summary != null && details != null) {
            val coverId = details?.id ?: summary.id
            val hasCover = details?.hasCover ?: summary.hasCover
            val accessToken = viewModel.tokens?.accessToken
            Row(
                modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Box(
                    modifier = Modifier
                        .size(72.dp)
                        .clip(RoundedCornerShape(12.dp))
                        .background(JestyColors.SurfaceElevated)
                        .clickable(enabled = canEdit) { coverPicker.launch("image/*") },
                    contentAlignment = Alignment.Center,
                ) {
                    if (hasCover && accessToken != null) {
                        AsyncImage(
                            model = ImageRequest.Builder(LocalContext.current)
                                .data(viewModel.playlistCoverUrl(coverId))
                                .addHeader("Authorization", "Bearer $accessToken")
                                .crossfade(true)
                                .build(),
                            contentDescription = "Playlist cover",
                            contentScale = ContentScale.Crop,
                            modifier = Modifier.fillMaxSize(),
                        )
                    } else {
                        Text("♪", color = JestyColors.Muted, fontSize = 24.sp)
                    }
                }
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    if (canEdit) {
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            PillButton(
                                text = "Change cover",
                                secondary = true,
                                onClick = { coverPicker.launch("image/*") },
                            )
                            if (hasCover) {
                                PillButton(
                                    text = "Remove",
                                    secondary = true,
                                    onClick = {
                                        viewModel.removePlaylistCover(coverId) { reloadNonce += 1 }
                                    },
                                )
                            }
                        }
                    }
                }
            }
        }
        if (!description.isNullOrBlank()) {
            Text(
                text = description,
                color = JestyColors.Secondary,
                fontSize = 12.sp,
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
            )
        }
        if (allSongs.isNotEmpty()) {
            Row(
                modifier = Modifier
                    .horizontalScroll(rememberScrollState())
                    .padding(horizontal = 16.dp, vertical = 8.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                PillButton(
                    text = "Play",
                    onClick = {
                        if (seedsRadio) {
                            viewModel.player.play(
                                allSongs[0],
                                listOf(allSongs[0]),
                                0,
                                radioQueue = allSongs,
                            )
                        } else {
                            viewModel.player.play(allSongs[0], allSongs, 0)
                        }
                    },
                    icon = Icons.Default.PlayArrow,
                )
                PillButton(
                    text = "Shuffle",
                    onClick = {
                        if (seedsRadio) {
                            val shuffled = allSongs.shuffled()
                            viewModel.player.play(
                                shuffled[0],
                                listOf(shuffled[0]),
                                0,
                                radioQueue = shuffled,
                            )
                        } else {
                            val shuffled = allSongs.shuffled()
                            viewModel.player.play(shuffled[0], shuffled, 0)
                        }
                    },
                    icon = Icons.Default.Shuffle,
                    secondary = true,
                )
                if (customSmartSummary != null) {
                    PillButton(
                        text = "Edit",
                        onClick = { showSmartEditor = true },
                        secondary = true,
                    )
                }
                if (summary != null && details != null) {
                    if (viewModel.offline.isDownloaded(summary.id)) {
                        PillButton(
                            text = "Remove download",
                            onClick = { viewModel.removeOfflinePlaylist(summary.id) },
                            secondary = true,
                        )
                    } else if (viewModel.offline.isDownloading(summary.id)) {
                        Text(
                            text = "Downloading ${viewModel.offline.progressDone}/${viewModel.offline.progressTotal}…",
                            color = JestyColors.Secondary,
                            fontSize = 11.sp,
                            modifier = Modifier.align(Alignment.CenterVertically),
                        )
                    } else {
                        PillButton(
                            text = "Download",
                            onClick = { details?.let { viewModel.downloadPlaylist(it) } },
                            icon = Icons.Default.Download,
                            secondary = true,
                        )
                    }
                    PillButton(text = "Send", onClick = { showSend = true }, secondary = true)
                    details?.let { current ->
                        PillButton(
                            text = "Share",
                            secondary = true,
                            onClick = {
                                viewModel.sharePlaylistFile(current) { file ->
                                    if (file != null) {
                                        shareFile(context, file, "application/json", "Share playlist")
                                    }
                                }
                            },
                        )
                    }
                    if (details != null) {
                        PillButton(
                            text = "Export",
                            onClick = {
                                val safeName = title.replace(Regex("[^A-Za-z0-9 -]+"), "").trim().ifBlank { "playlist" }
                                exportPicker.launch("$safeName.jesty-playlist.json")
                            },
                            secondary = true,
                        )
                    }
                }
            }
            OutlinedTextField(
                value = query,
                onValueChange = { query = it },
                modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
                placeholder = { Text(if (allSongs.isNotEmpty()) "Search in this playlist" else "No songs match") },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
            )
        }
        ErrorNote(error)
        ErrorNote(viewModel.offline.errorMessage)
        NoticeNote(viewModel.actionNotice)
        ErrorNote(viewModel.actionError)
        if (loading && allSongs.isEmpty()) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                CircularProgressIndicator(color = JestyColors.Accent)
            }
        } else if (allSongs.isEmpty()) {
            Text(
                text = "This playlist is empty. Tap + to add songs.",
                color = JestyColors.Secondary,
                fontSize = 13.sp,
                modifier = Modifier.padding(16.dp),
            )
        } else if (songs.isEmpty()) {
            Text(
                text = "No songs match \"${query.trim()}\".",
                color = JestyColors.Secondary,
                fontSize = 13.sp,
                modifier = Modifier.padding(16.dp),
            )
        } else {
            LazyColumn(Modifier.fillMaxSize()) {
                itemsIndexed(songs, key = { index, song -> "$index-${song.id}" }) { index, song ->
                    SongRow(
                        song = song,
                        viewModel = viewModel,
                        isCurrent = viewModel.player.currentSong?.id == song.id,
                        onPlay = {
                            if (seedsRadio) {
                                viewModel.player.play(
                                    song,
                                    listOf(song),
                                    0,
                                    radioQueue = songs,
                                )
                            } else {
                                viewModel.player.play(song, songs, index)
                            }
                        },
                        onPlayNext = { viewModel.player.playNext(song) },
                        onAddToQueue = { viewModel.player.addToQueue(song) },
                        onRemoveFromPlaylist = if (canEdit && playlistId != null) {
                            {
                                scope.launch {
                                    try {
                                        viewModel.removeSongFromPlaylist(playlistId, song.id)
                                        reloadNonce += 1
                                    } catch (failure: Exception) {
                                        error = failure.message ?: "Could not remove that song."
                                    }
                                }
                            }
                        } else {
                            null
                        },
                    )
                }
                item { Spacer(Modifier.height(16.dp)) }
            }
        }
    }
    if (showSend) {
        SendCardDialog(
            viewModel = viewModel,
            kind = "playlist",
            title = title,
            subtitle = "${allSongs.size} songs",
            playlistId = details?.id,
        ) { showSend = false }
    }
    val currentDetails = details
    if (showMembers && currentDetails != null) {
        PlaylistMembersDialog(
            viewModel = viewModel,
            playlistId = currentDetails.id,
            members = currentDetails.members.orEmpty(),
            canManage = isOwner,
            onChanged = { reloadNonce += 1 },
        ) { showMembers = false }
    }
    if (showAddSongs && playlistId != null) {
        AddSongsDialog(
            viewModel = viewModel,
            playlistId = playlistId,
            existingIds = allSongs.map { it.id }.toSet(),
            onChanged = { reloadNonce += 1 },
        ) { showAddSongs = false }
    }
    if (confirmDelete && currentDetails != null) {
        val deleteId = currentDetails.id
        AlertDialog(
            onDismissRequest = { confirmDelete = false },
            containerColor = JestyColors.Surface,
            title = { Text("Delete $title?", color = JestyColors.Text) },
            text = {
                Text(
                    "This also removes its downloaded copy from this phone, if there is one.",
                    color = JestyColors.Secondary,
                    fontSize = 13.sp,
                )
            },
            confirmButton = {
                TextButton(onClick = {
                    confirmDelete = false
                    scope.launch {
                        try {
                            viewModel.deletePlaylist(deleteId)
                            viewModel.removeOfflinePlaylist(deleteId)
                            onBack()
                        } catch (failure: Exception) {
                            error = failure.message ?: "Could not delete this playlist."
                        }
                    }
                }) {
                    Text("Delete playlist", color = JestyColors.Accent)
                }
            },
            dismissButton = {
                TextButton(onClick = { confirmDelete = false }) {
                    Text("Cancel", color = JestyColors.Secondary)
                }
            },
        )
    }
    if (showSmartEditor && customSmartSummary != null) {
        SmartPlaylistEditorDialog(
            viewModel = viewModel,
            initial = customSmartSummary,
            onDismiss = { showSmartEditor = false },
            onSaved = { updated ->
                showSmartEditor = false
                smartDetails = SmartPlaylistDetails(
                    id = updated.id,
                    name = updated.name,
                    description = updated.description,
                    songs = updated.songs,
                    custom = updated.custom,
                    rules = updated.rules,
                )
                reloadNonce += 1
            },
            onDeleted = {
                showSmartEditor = false
                onBack()
            },
        )
    }
    if (confirmLeave && playlistId != null) {
        AlertDialog(
            onDismissRequest = { confirmLeave = false },
            containerColor = JestyColors.Surface,
            title = { Text("Leave $title?", color = JestyColors.Text) },
            text = {
                Text(
                    "This also removes its downloaded copy from this phone, if there is one.",
                    color = JestyColors.Secondary,
                    fontSize = 13.sp,
                )
            },
            confirmButton = {
                TextButton(onClick = {
                    confirmLeave = false
                    scope.launch {
                        try {
                            viewModel.leavePlaylist(playlistId)
                            viewModel.removeOfflinePlaylist(playlistId)
                            onBack()
                        } catch (failure: Exception) {
                            error = failure.message ?: "Could not leave this playlist."
                        }
                    }
                }) {
                    Text("Leave playlist", color = JestyColors.Accent)
                }
            },
            dismissButton = {
                TextButton(onClick = { confirmLeave = false }) {
                    Text("Cancel", color = JestyColors.Secondary)
                }
            },
        )
    }
}

private val radioGenres = listOf(
    "pop", "rock", "jazz", "classical", "electronic", "dance", "hip hop", "news",
    "talk", "chillout", "ambient", "metal", "folk", "blues", "country", "reggae",
    "latin", "soul", "funk", "house", "techno", "oldies", "top 40",
)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun RadioScreen(viewModel: JestyViewModel, onOpenProfile: () -> Unit = {}) {
    var refreshing by remember { mutableStateOf(false) }
    var query by remember { mutableStateOf("") }
    var country by remember { mutableStateOf("") }
    var tag by remember { mutableStateOf("") }
    var countries by remember { mutableStateOf<List<RadioCountry>>(emptyList()) }
    var stations by remember { mutableStateOf<List<RadioStation>>(emptyList()) }
    var loading by remember { mutableStateOf(true) }
    var error by remember { mutableStateOf<String?>(null) }
    var countryMenu by remember { mutableStateOf(false) }
    var refreshCounter by remember { mutableStateOf(0) }
    val scope = rememberCoroutineScope()
    val selectedCountryName = countries.firstOrNull { it.code == country }?.name ?: "All countries"

    fun search() {
        loading = true
        error = null
        scope.launch {
            try {
                stations = viewModel.fetchRadio(query, country, tag)
            } catch (failure: Exception) {
                error = failure.message ?: "Could not reach the radio directory."
            } finally {
                loading = false
            }
        }
    }

    LaunchedEffect(Unit) {
        try {
            countries = viewModel.fetchRadioCountries()
        } catch (_: Exception) {
            // The country list is optional; search still works without it.
        }
    }
    LaunchedEffect(query, country, tag, refreshCounter) {
        if (query.isNotBlank() || refreshCounter > 0) delay(250)
        search()
    }

    PullToRefreshBox(
        isRefreshing = refreshing,
        onRefresh = {
            refreshing = true
            scope.launch {
                error = null
                try {
                    stations = viewModel.fetchRadio(query, country, tag)
                } catch (failure: Exception) {
                    error = failure.message ?: "Could not reach the radio directory."
                } finally {
                    refreshing = false
                }
            }
        },
        modifier = Modifier.fillMaxSize(),
    ) {
    Column(Modifier.fillMaxSize()) {
        JestyTopBar(title = "Radio", subtitle = "Internet radio") {
            IconButton(onClick = onOpenProfile) {
                UserAvatar(
                    viewModel = viewModel,
                    userId = viewModel.tokens?.userId,
                    hasAvatar = viewModel.accountProfile?.hasAvatar == true,
                    size = 36.dp,
                    contentDescription = "Open profile",
                )
            }
        }
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            OutlinedTextField(
                value = query,
                onValueChange = { query = it },
                modifier = Modifier.weight(1f),
                placeholder = { Text("Stations, cities, genres") },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                singleLine = true,
            )
            IconButton(onClick = { refreshCounter += 1 }) {
                Icon(Icons.Default.Search, contentDescription = "Search radio", tint = JestyColors.Text)
            }
        }
        if (query.isBlank()) {
            Row(
                modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box {
                    PillButton(
                        text = selectedCountryName,
                        secondary = true,
                        onClick = { countryMenu = true },
                    )
                    DropdownMenu(
                        expanded = countryMenu,
                        onDismissRequest = { countryMenu = false },
                        containerColor = JestyColors.SurfaceElevated,
                    ) {
                        DropdownMenuItem(
                            text = { Text("All countries", color = if (country.isEmpty()) JestyColors.Accent else JestyColors.Text) },
                            onClick = {
                                countryMenu = false
                                country = ""
                            },
                        )
                        countries.forEach { item ->
                            DropdownMenuItem(
                                text = { Text("${item.name} (${item.stationCount})", color = if (country == item.code) JestyColors.Accent else JestyColors.Text) },
                                onClick = {
                                    countryMenu = false
                                    country = item.code
                                },
                            )
                        }
                    }
                }
            }
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState())
                    .padding(horizontal = 16.dp, vertical = 4.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                radioGenres.forEach { genre ->
                    PillButton(
                        text = genre.replaceFirstChar { it.uppercase() },
                        secondary = tag != genre,
                        onClick = { tag = if (tag == genre) "" else genre },
                    )
                }
            }
        }
        ErrorNote(error)
        if (loading && stations.isEmpty()) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                CircularProgressIndicator(color = JestyColors.Accent)
            }
        } else if (stations.isEmpty() && !loading) {
            Text(
                "No stations found. Try another name, or clear the country and genre filters.",
                color = JestyColors.Secondary,
                fontSize = 13.sp,
                modifier = Modifier.padding(16.dp),
            )
        } else {
            if (loading) {
                LinearProgressIndicator(
                    modifier = Modifier.fillMaxWidth(),
                    color = JestyColors.Accent,
                    trackColor = JestyColors.Line,
                )
            }
            LazyVerticalGrid(
                columns = GridCells.Fixed(2),
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(16.dp),
                horizontalArrangement = Arrangement.spacedBy(14.dp),
                verticalArrangement = Arrangement.spacedBy(18.dp),
            ) {
                gridItemsIndexed(stations, key = { index, station -> "$index-${station.id}" }) { _, station ->
                    val playing = viewModel.player.isRadio && viewModel.player.radioStation?.id == station.id
                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable { viewModel.player.playRadio(station) },
                    ) {
                        Box(
                            modifier = Modifier
                                .fillMaxWidth()
                                .aspectRatio(1f)
                                .clip(RoundedCornerShape(12.dp))
                                .background(JestyColors.SurfaceElevated)
                                .then(
                                    if (playing) {
                                        Modifier.border(2.dp, JestyColors.Accent, RoundedCornerShape(12.dp))
                                    } else {
                                        Modifier.border(0.5.dp, JestyColors.Line, RoundedCornerShape(12.dp))
                                    },
                                ),
                            contentAlignment = Alignment.Center,
                        ) {
                            val favicon = station.favicon?.takeIf { it.isNotBlank() }
                            if (favicon != null) {
                                AsyncImage(
                                    model = favicon,
                                    contentDescription = station.name,
                                    contentScale = ContentScale.Crop,
                                    modifier = Modifier.fillMaxSize(),
                                )
                            } else {
                                Icon(
                                    Icons.Default.Radio,
                                    contentDescription = null,
                                    tint = if (playing) JestyColors.Accent else JestyColors.Muted,
                                    modifier = Modifier.size(30.dp),
                                )
                            }
                            Box(
                                modifier = Modifier
                                    .align(Alignment.BottomEnd)
                                    .padding(6.dp)
                                    .size(28.dp)
                                    .clip(CircleShape)
                                    .background(if (playing) JestyColors.Accent else JestyColors.Accent),
                                contentAlignment = Alignment.Center,
                            ) {
                                if (playing) {
                                    Text("LIVE", color = Color.White, fontWeight = FontWeight.Bold, fontSize = 7.sp)
                                } else {
                                    Icon(Icons.Default.PlayArrow, contentDescription = "Play station", tint = Color.White, modifier = Modifier.size(16.dp))
                                }
                            }
                        }
                        Spacer(Modifier.height(6.dp))
                        Text(
                            station.name,
                            color = if (playing) JestyColors.Accent else JestyColors.Text,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 13.sp,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        Text(
                            station.metaLine(),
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
}

private enum class ProfileTab(val label: String) {
    Account("Account"),
    Equalizer("Equalizer"),
    Downloads("Downloads"),
    Library("Library"),
    Server("Server"),
}

@Composable
fun ProfileScreen(
    viewModel: JestyViewModel,
    onOpenRecap: () -> Unit,
    onClose: (() -> Unit)? = null,
) {
    if (onClose != null) {
        androidx.activity.compose.BackHandler(onBack = onClose)
    }
    val tokens = viewModel.tokens
    val context = LocalContext.current
    val profile = viewModel.accountProfile
    val isAdmin = tokens?.role == "admin"
    val tabs = remember(isAdmin) {
        if (isAdmin) {
            ProfileTab.entries
        } else {
            listOf(ProfileTab.Account, ProfileTab.Equalizer, ProfileTab.Downloads)
        }
    }
    var selectedTab by remember { mutableStateOf(ProfileTab.Account) }
    var confirmDeleteAccount by remember { mutableStateOf(false) }
    val activeTab = if (selectedTab in tabs) selectedTab else ProfileTab.Account

    val avatarPicker = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        if (uri != null) viewModel.uploadAvatar(uri)
    }
    LaunchedEffect(Unit) {
        EqualizerRuntime.initialize(context)
        EqualizerRuntime.refreshOutputDevice()
        viewModel.loadAccountProfile()
        if (isAdmin) {
            viewModel.loadGenreLookup()
            viewModel.loadAudioAnalysis()
            viewModel.loadLibraryLocation()
            viewModel.loadInvites()
            viewModel.loadAdminUsers()
            viewModel.loadServerSettings()
        }
    }
    Column(
        modifier = Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState()),
    ) {
        JestyTopBar(title = "Profile", subtitle = "", onBack = onClose)

        // Flat horizontal identity header matching desktop & iOS.
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            UserAvatar(
                viewModel = viewModel,
                userId = profile?.userId ?: tokens?.userId,
                hasAvatar = profile?.hasAvatar == true,
                size = 64.dp,
                contentDescription = "Profile photo",
            )
            Spacer(Modifier.width(16.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Text(
                        text = profile?.username ?: tokens?.username ?: "",
                        color = JestyColors.Text,
                        fontWeight = FontWeight.Bold,
                        fontSize = 19.sp,
                        maxLines = 1,
                    )
                    Text(
                        text = if (isAdmin) "Administrator" else "Member",
                        color = if (isAdmin) JestyColors.Accent else JestyColors.Secondary,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.SemiBold,
                        modifier = Modifier
                            .clip(RoundedCornerShape(5.dp))
                            .background(if (isAdmin) JestyColors.Accent.copy(alpha = 0.14f) else JestyColors.Surface)
                            .padding(horizontal = 7.dp, vertical = 2.dp),
                    )
                }
                profile?.email?.takeIf { it.isNotBlank() }?.let { email ->
                    Text(email, color = JestyColors.Muted, fontSize = 12.sp, maxLines = 1)
                }
                Row(
                    horizontalArrangement = Arrangement.spacedBy(14.dp),
                    modifier = Modifier.padding(top = 4.dp),
                ) {
                    Text(
                        text = "Change photo",
                        color = JestyColors.Accent,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold,
                        modifier = Modifier.clickable { avatarPicker.launch("image/*") },
                    )
                    if (profile?.hasAvatar == true) {
                        Text(
                            text = "Remove",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                            fontWeight = FontWeight.Medium,
                            modifier = Modifier.clickable { viewModel.removeAvatar() },
                        )
                    }
                }
            }
        }

        Spacer(Modifier.height(6.dp))

        // Underline tab bar matching desktop & iOS.
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(horizontal = 20.dp),
            horizontalArrangement = Arrangement.spacedBy(22.dp),
        ) {
            tabs.forEach { item ->
                val selected = activeTab == item
                Column(
                    modifier = Modifier.clickable { selectedTab = item },
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Text(
                        text = item.label,
                        color = if (selected) JestyColors.Text else JestyColors.Secondary,
                        fontSize = 14.sp,
                        fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Medium,
                        modifier = Modifier.padding(vertical = 10.dp),
                    )
                    Box(
                        modifier = Modifier
                            .width(44.dp)
                            .height(2.dp)
                            .background(if (selected) JestyColors.Accent else Color.Transparent),
                    )
                }
            }
        }
        HorizontalDivider(color = JestyColors.Line)

        when (activeTab) {
            ProfileTab.Account -> {
                TasteProfileSection(viewModel)
                ProfileSectionBlock("Account") {
                    ProfileKeyValueRow("Username", profile?.username ?: tokens?.username ?: "—")
                    HorizontalDivider(color = JestyColors.Line)
                    ProfileKeyValueRow("Email", profile?.email?.takeIf { it.isNotBlank() } ?: "No email")
                    HorizontalDivider(color = JestyColors.Line)
                    ProfileKeyValueRow("Server", viewModel.serverUrl)
                }
                ChangePasswordSection(viewModel)
                ProfileSectionBlock("Playback") {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text("Normalise loudness (ReplayGain)", color = JestyColors.Text, fontSize = 14.sp)
                            Text("Use each track's analysed loudness.", color = JestyColors.Secondary, fontSize = 12.sp)
                        }
                        Switch(
                            checked = viewModel.normalizeLoudness,
                            onCheckedChange = { viewModel.updateNormalizeLoudness(it) },
                            colors = SwitchDefaults.colors(
                                checkedThumbColor = Color.White,
                                checkedTrackColor = JestyColors.Accent,
                            ),
                        )
                    }
                    Spacer(Modifier.height(6.dp))
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text("Crossfade", color = JestyColors.Text, fontSize = 14.sp)
                        Text(
                            text = if (viewModel.crossfadeSeconds == 0) "Off" else "${viewModel.crossfadeSeconds} s",
                            color = JestyColors.Secondary,
                            fontSize = 13.sp,
                            fontWeight = FontWeight.SemiBold,
                        )
                    }
                    Slider(
                        value = viewModel.crossfadeSeconds.toFloat(),
                        onValueChange = { viewModel.updateCrossfadeSeconds(it.roundToInt()) },
                        valueRange = 0f..12f,
                        steps = 11,
                        colors = SliderDefaults.colors(
                            thumbColor = JestyColors.Text,
                            activeTrackColor = JestyColors.Accent,
                            inactiveTrackColor = JestyColors.Line,
                        ),
                    )
                }
                RadioDjSection(viewModel)
                ScrobblingSection(viewModel)
                DevicesSection(viewModel)
                SessionsSection(viewModel)
                ProfileSectionBlock("Year in review") {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable(onClick = onOpenRecap)
                            .padding(vertical = 4.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(Modifier.weight(1f)) {
                            Text("Open year in review", color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                            Text("Your most played songs, artists and genres.", color = JestyColors.Secondary, fontSize = 12.sp)
                        }
                        Icon(Icons.Default.ChevronRight, contentDescription = null, tint = JestyColors.Muted)
                    }
                }
                ProfileSectionBlock("Updates") {
                    Text(
                        text = "Jesty ${viewModel.currentVersionName()}",
                        color = JestyColors.Text,
                        fontWeight = FontWeight.SemiBold,
                        fontSize = 14.sp,
                    )
                    val update = viewModel.availableUpdate
                    if (update != null) {
                        Text(
                            text = "Version ${update.version} is available.",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                        )
                        if (viewModel.updateDownloading) {
                            LinearProgressIndicator(
                                progress = { viewModel.updateProgress },
                                modifier = Modifier.fillMaxWidth(),
                                color = JestyColors.Accent,
                                trackColor = JestyColors.Line,
                            )
                        }
                        if (viewModel.needsInstallPermission) {
                            Text(
                                text = "Allow Jesty to install updates in the system settings, then tap the update button again.",
                                color = JestyColors.Secondary,
                                fontSize = 11.sp,
                            )
                            PillButton(
                                text = "Allow app installs",
                                onClick = {
                                    viewModel.clearInstallPermissionPrompt()
                                    val intent = Intent(
                                        Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                                        Uri.parse("package:${context.packageName}"),
                                    ).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                                    context.startActivity(intent)
                                },
                                secondary = true,
                            )
                        }
                        PillButton(
                            text = if (viewModel.updateDownloading) "Downloading…" else "Download & update",
                            onClick = { viewModel.updateAction() },
                            icon = Icons.Default.Download,
                            enabled = !viewModel.updateDownloading,
                        )
                    } else {
                        PillButton(
                            text = if (viewModel.updateChecking) "Checking…" else "Check for updates",
                            onClick = { viewModel.checkForUpdates() },
                            secondary = true,
                            enabled = !viewModel.updateChecking,
                        )
                    }
                    ErrorNote(viewModel.updateError)
                    NoticeNote(viewModel.updateNotice)
                }
                ProfileSectionBlock("Delete account") {
                    Text(
                        text = "Permanently delete your account, playlists, likes, downloads and listening history from the server. This cannot be undone.",
                        color = JestyColors.Secondary,
                        fontSize = 12.sp,
                    )
                    ErrorNote(viewModel.accountDeleteError)
                    PillButton(
                        text = if (viewModel.accountDeleteBusy) "Deleting…" else "Delete account",
                        onClick = {
                            viewModel.clearAccountDeleteError()
                            confirmDeleteAccount = true
                        },
                        enabled = !viewModel.accountDeleteBusy,
                    )
                }
            }

            ProfileTab.Equalizer -> {
                EqualizerSection()
            }

            ProfileTab.Downloads -> {
                DownloadsSection(viewModel)
            }

            ProfileTab.Library -> {
                AdminLibrarySections(viewModel)
            }

            ProfileTab.Server -> {
                AdminServerSections(viewModel)
                AdminServerSettingsSection(viewModel)
                AdminInvitesSection(viewModel)
                AdminAccountsSection(viewModel)
            }
        }

        Column(modifier = Modifier.padding(horizontal = 20.dp, vertical = 20.dp)) {
            PillButton(
                text = "Sign out",
                onClick = { viewModel.signOut() },
                secondary = true,
            )
        }
        Spacer(Modifier.height(16.dp))
    }
    if (confirmDeleteAccount) {
        AlertDialog(
            onDismissRequest = {
                if (!viewModel.accountDeleteBusy) confirmDeleteAccount = false
            },
            containerColor = JestyColors.Surface,
            title = { Text("Delete your account?", color = JestyColors.Text) },
            text = {
                Text(
                    "This permanently deletes your account, playlists, likes, downloads and listening history from the server. This cannot be undone.",
                    color = JestyColors.Secondary,
                    fontSize = 13.sp,
                )
            },
            confirmButton = {
                TextButton(
                    onClick = {
                        confirmDeleteAccount = false
                        viewModel.deleteAccount()
                    },
                    enabled = !viewModel.accountDeleteBusy,
                ) {
                    Text("Delete account", color = JestyColors.Accent)
                }
            },
            dismissButton = {
                TextButton(
                    onClick = { confirmDeleteAccount = false },
                    enabled = !viewModel.accountDeleteBusy,
                ) {
                    Text("Cancel", color = JestyColors.Secondary)
                }
            },
        )
    }
}

@Composable
private fun StatTile(value: String, label: String, modifier: Modifier = Modifier) {
    Column(
        modifier = modifier
            .clip(RoundedCornerShape(12.dp))
            .background(JestyColors.Surface)
            .padding(vertical = 12.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(value, color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 16.sp, maxLines = 1)
        Text(label, color = JestyColors.Secondary, fontSize = 10.sp)
    }
}

private fun listeningText(seconds: Int): String {
    val hours = seconds / 3600
    val minutes = (seconds % 3600) / 60
    return if (hours > 0) "$hours h $minutes m" else "$minutes min"
}

@Composable
fun RecapDialog(viewModel: JestyViewModel, onDismiss: () -> Unit) {
    var year by remember { mutableIntStateOf(Calendar.getInstance().get(Calendar.YEAR)) }
    var recap by remember { mutableStateOf<YearRecap?>(null) }
    var loading by remember { mutableStateOf(true) }
    var error by remember { mutableStateOf<String?>(null) }

    LaunchedEffect(year) {
        loading = true
        error = null
        try {
            recap = viewModel.fetchRecap(year)
        } catch (failure: Exception) {
            error = failure.message ?: "Could not load your recap."
        }
        loading = false
    }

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
                        Text("$year wrapped", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 22.sp)
                        Text("Year in review", color = JestyColors.Secondary, fontSize = 12.sp)
                    }
                    PillButton("${year - 1}", onClick = { year -= 1 }, secondary = true)
                    Spacer(Modifier.width(6.dp))
                    if (year < Calendar.getInstance().get(Calendar.YEAR)) {
                        PillButton("${year + 1}", onClick = { year += 1 }, secondary = true)
                    }
                }
                ErrorNote(error)
                if (loading && recap == null) {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(32.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        CircularProgressIndicator(color = JestyColors.Accent)
                    }
                }
                recap?.let { data ->
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(vertical = 12.dp),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        StatTile("${data.totalPlays}", "plays", Modifier.weight(1f))
                        StatTile(listeningText(data.listeningSeconds), "listened", Modifier.weight(1f))
                        StatTile("${data.uniqueSongs}", "songs", Modifier.weight(1f))
                        StatTile("${data.uniqueArtists}", "artists", Modifier.weight(1f))
                    }
                    Text("By month", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 15.sp)
                    val months = List(12) { index -> data.monthlyPlays.getOrNull(index) ?: 0 }
                    val maxCount = max(1, months.maxOrNull() ?: 1)
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(120.dp)
                            .padding(vertical = 8.dp),
                        verticalAlignment = Alignment.Bottom,
                        horizontalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        months.forEachIndexed { index, count ->
                            Column(
                                modifier = Modifier.weight(1f),
                                horizontalAlignment = Alignment.CenterHorizontally,
                                verticalArrangement = Arrangement.Bottom,
                            ) {
                                Box(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .height((max(2, count * 80 / maxCount)).dp)
                                        .clip(RoundedCornerShape(3.dp))
                                        .background(if (count > 0) JestyColors.Accent else JestyColors.Line),
                                )
                                Text(
                                    text = listOf("J", "F", "M", "A", "M", "J", "J", "A", "S", "O", "N", "D")[index],
                                    color = JestyColors.Muted,
                                    fontSize = 9.sp,
                                )
                            }
                        }
                    }
                    SectionTitle("Top songs")
                    if (data.topSongs.isEmpty()) {
                        Text("No plays in ${data.year}.", color = JestyColors.Secondary, fontSize = 12.sp)
                    }
                    data.topSongs.forEach { item ->
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(vertical = 5.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(Modifier.weight(1f)) {
                                Text(item.song.title, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Text(item.song.artist ?: "Unknown artist", color = JestyColors.Secondary, fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            }
                            Text("${item.playCount} plays", color = JestyColors.Secondary, fontSize = 11.sp)
                        }
                    }
                    SectionTitle("Top artists")
                    if (data.topArtists.isEmpty()) {
                        Text("No artists yet.", color = JestyColors.Secondary, fontSize = 12.sp)
                    }
                    data.topArtists.forEach { artist ->
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(vertical = 5.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(artist.name, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 13.sp, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text("${artist.playCount} plays", color = JestyColors.Secondary, fontSize = 11.sp)
                        }
                    }
                    SectionTitle("Top genres")
                    if (data.topGenres.isEmpty()) {
                        Text("No genre tags on the songs played this year.", color = JestyColors.Secondary, fontSize = 12.sp)
                    }
                    data.topGenres.forEach { genre ->
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(vertical = 5.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(genre.name, color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 13.sp, modifier = Modifier.weight(1f))
                            Text("${genre.playCount} plays", color = JestyColors.Secondary, fontSize = 11.sp)
                        }
                    }
                    Spacer(Modifier.height(24.dp))
                }
            }
        }
    }
}
