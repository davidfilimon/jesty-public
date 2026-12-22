package com.jesty.android

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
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
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import kotlinx.coroutines.launch

@Composable
private fun fieldColors() = OutlinedTextFieldDefaults.colors(
    focusedContainerColor = JestyColors.Background,
    unfocusedContainerColor = JestyColors.Surface,
    focusedBorderColor = JestyColors.Accent,
    unfocusedBorderColor = JestyColors.Line,
)

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun FacetChip(
    label: String,
    count: Int,
    checked: Boolean,
    onToggle: () -> Unit,
) {
    Row(
        modifier = Modifier
            .clip(RoundedCornerShape(10.dp))
            .background(JestyColors.SurfaceElevated)
            .clickable(onClick = onToggle)
            .padding(end = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Checkbox(checked = checked, onCheckedChange = { onToggle() })
        Text(label, color = JestyColors.Text, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Spacer(Modifier.width(6.dp))
        Text(count.toString(), color = JestyColors.Muted, fontSize = 11.sp)
    }
}

/**
 * Shared genre/language/artist picker used by first-run onboarding and the
 * Profile taste section. Every section is optional; an empty list keeps the
 * whole library welcome.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun TastePickerDialog(
    profile: TasteProfile,
    onboarding: Boolean,
    busy: Boolean,
    error: String?,
    onSave: (genres: List<String>, origins: List<String>, artists: List<String>) -> Unit,
    onSkip: (() -> Unit)? = null,
    onDismiss: (() -> Unit)? = null,
) {
    var step by remember(profile) { mutableStateOf(0) }
    val stepLabels = listOf("Genres", "Languages & scenes", "Artists")
    var genres by remember(profile) { mutableStateOf(profile.genres.toSet()) }
    var origins by remember(profile) { mutableStateOf(profile.origins.toSet()) }
    var artists by remember(profile) { mutableStateOf(profile.artists.toSet()) }
    var artistQuery by remember { mutableStateOf("") }

    fun toggle(current: Set<String>, value: String): Set<String> =
        if (value in current) current - value else current + value

    val artistMatches = remember(profile.availableArtists, artistQuery) {
        val query = artistQuery.trim().lowercase()
        val list = if (query.isEmpty()) {
            profile.availableArtists
        } else {
            profile.availableArtists.filter { it.name.lowercase().contains(query) }
        }
        list.take(120)
    }

    Dialog(
        onDismissRequest = { if (!busy && onDismiss != null) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Surface(Modifier.fillMaxSize(), color = JestyColors.Background) {
            Column(Modifier.fillMaxSize()) {
                Row(
                    modifier = Modifier.fillMaxWidth().padding(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    if (onDismiss != null) {
                        IconButton(onClick = onDismiss, enabled = !busy) {
                            Icon(Icons.Default.Close, "Close taste picker", tint = JestyColors.Text)
                        }
                    } else {
                        Spacer(Modifier.width(8.dp))
                    }
                    Column(Modifier.weight(1f)) {
                        Text(
                            if (onboarding) "Pick what you want to hear" else "Your taste",
                            color = JestyColors.Text,
                            fontWeight = FontWeight.Bold,
                            fontSize = 20.sp,
                        )
                        Text(
                            "Choose genres, languages or artists you want in recommendations, smart playlists and Daily mixes. Leave a section empty to keep everything.",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                        )
                        Text(
                            "Step ${step + 1} of ${stepLabels.size} · ${stepLabels[step]}",
                            color = JestyColors.Accent,
                            fontSize = 12.sp,
                            fontWeight = FontWeight.SemiBold,
                        )
                    }
                }
                HorizontalDivider(color = JestyColors.Line)

                Column(
                    modifier = Modifier
                        .weight(1f)
                        .verticalScroll(rememberScrollState())
                        .padding(horizontal = 16.dp, vertical = 12.dp),
                    verticalArrangement = Arrangement.spacedBy(16.dp),
                ) {
                    when (step) {
                        0 -> {
                            Text("Genres", color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                            if (profile.availableGenres.isEmpty()) {
                                Text("No genre tags have been found in the library yet.", color = JestyColors.Secondary, fontSize = 12.sp)
                            } else {
                                FlowRow(
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    verticalArrangement = Arrangement.spacedBy(8.dp),
                                ) {
                                    profile.availableGenres.forEach { facet ->
                                        FacetChip(
                                            label = facet.label,
                                            count = facet.songCount,
                                            checked = facet.id in genres,
                                            onToggle = { genres = toggle(genres, facet.id) },
                                        )
                                    }
                                }
                            }
                        }
                        1 -> {
                            Text("Languages & scenes", color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                            if (profile.availableOrigins.isEmpty()) {
                                Text("No language or scene tags have been found yet.", color = JestyColors.Secondary, fontSize = 12.sp)
                            } else {
                                FlowRow(
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    verticalArrangement = Arrangement.spacedBy(8.dp),
                                ) {
                                    profile.availableOrigins.forEach { facet ->
                                        FacetChip(
                                            label = facet.label,
                                            count = facet.songCount,
                                            checked = facet.id in origins,
                                            onToggle = { origins = toggle(origins, facet.id) },
                                        )
                                    }
                                }
                            }
                        }
                        else -> {
                            Text("Artists", color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                            if (profile.availableArtists.isEmpty()) {
                                Text("Artists appear here once songs are indexed.", color = JestyColors.Secondary, fontSize = 12.sp)
                            } else {
                                OutlinedTextField(
                                    value = artistQuery,
                                    onValueChange = { artistQuery = it },
                                    modifier = Modifier.fillMaxWidth(),
                                    placeholder = { Text("Search artists", color = JestyColors.Muted) },
                                    singleLine = true,
                                    shape = RoundedCornerShape(8.dp),
                                    colors = fieldColors(),
                                )
                                val selectedCount = artists.size
                                if (selectedCount > 0) {
                                    Text(
                                        "$selectedCount artist${if (selectedCount == 1) "" else "s"} selected",
                                        color = JestyColors.Secondary,
                                        fontSize = 12.sp,
                                    )
                                }
                                FlowRow(
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    verticalArrangement = Arrangement.spacedBy(8.dp),
                                ) {
                                    artistMatches.forEach { artist ->
                                        FacetChip(
                                            label = artist.name,
                                            count = artist.songCount,
                                            checked = artist.name in artists,
                                            onToggle = { artists = toggle(artists, artist.name) },
                                        )
                                    }
                                }
                            }
                        }
                    }
                }

                ErrorNote(error)
                HorizontalDivider(color = JestyColors.Line)
                Row(
                    modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    if (onSkip != null) {
                        PillButton(
                            text = "Skip — show everything",
                            enabled = !busy,
                            secondary = true,
                            onClick = onSkip,
                        )
                    } else {
                        Spacer(Modifier.weight(1f))
                    }
                    if (onDismiss != null) {
                        PillButton(
                            text = "Cancel",
                            enabled = !busy,
                            secondary = true,
                            onClick = onDismiss,
                        )
                    }
                    if (step > 0) {
                        PillButton(
                            text = "Back",
                            enabled = !busy,
                            secondary = true,
                            onClick = { step -= 1 },
                        )
                    }
                    if (step < stepLabels.lastIndex) {
                        PillButton(
                            text = "Next",
                            enabled = !busy,
                            onClick = { step += 1 },
                        )
                    } else {
                        PillButton(
                            text = if (busy) "Saving…" else if (onboarding) "Save and start listening" else "Save taste",
                            enabled = !busy,
                            onClick = { onSave(genres.toList(), origins.toList(), artists.toList()) },
                        )
                    }
                }
            }
        }
    }
}

/** Profile card for the taste allow-lists, backed by the same profile as onboarding. */
@Composable
fun TasteProfileSection(viewModel: JestyViewModel) {
    val profile = viewModel.tasteProfile
    var editing by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    var notice by remember { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()

    LaunchedEffect(Unit) {
        if (viewModel.tasteProfile == null) viewModel.loadTasteProfile()
    }

    ProfileSectionBlock("Your taste") {
        Text(
            "Choose the genres, languages and artists you want in recommendations, smart playlists and Daily mixes. Leave it empty to hear everything on the server.",
            color = JestyColors.Secondary,
            fontSize = 12.sp,
        )
        ErrorNote(error)
        NoticeNote(notice)
        if (profile == null) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                CircularProgressIndicator(color = JestyColors.Accent, modifier = Modifier.size(16.dp), strokeWidth = 2.dp)
                Text("Loading your taste…", color = JestyColors.Secondary, fontSize = 12.sp)
            }
        } else {
            val hasLibrary = profile.availableGenres.isNotEmpty() ||
                profile.availableOrigins.isNotEmpty() ||
                profile.availableArtists.isNotEmpty()
            if (!hasLibrary) {
                Text(
                    "Add some songs to the server first, then you can pick genres, languages and artists here.",
                    color = JestyColors.Secondary,
                    fontSize = 12.sp,
                )
            } else {
                val genreLabels = profile.availableGenres.associate { it.id to it.label }
                val originLabels = profile.availableOrigins.associate { it.id to it.label }
                val lines = buildList {
                    if (profile.genres.isNotEmpty()) {
                        add("Genres: " + profile.genres.joinToString(", ") { genreLabels[it] ?: it })
                    }
                    if (profile.origins.isNotEmpty()) {
                        add("Languages: " + profile.origins.joinToString(", ") { originLabels[it] ?: it })
                    }
                    if (profile.artists.isNotEmpty()) {
                        val shown = profile.artists.take(5).joinToString(", ")
                        val extra = if (profile.artists.size > 5) " +${profile.artists.size - 5}" else ""
                        add("Artists: $shown$extra")
                    }
                }
                Text(
                    if (lines.isEmpty()) "Everything is welcome right now." else lines.joinToString("\n"),
                    color = JestyColors.Text,
                    fontSize = 13.sp,
                )
            }
            PillButton(
                text = "Edit taste",
                enabled = hasLibrary && !busy,
                onClick = {
                    error = null
                    editing = true
                },
            )
        }
    }

    if (editing && profile != null) {
        TastePickerDialog(
            profile = profile,
            onboarding = false,
            busy = busy,
            error = error,
            onDismiss = { if (!busy) editing = false },
            onSave = { genres, origins, artists ->
                if (!busy) {
                    scope.launch {
                        busy = true
                        error = null
                        notice = null
                        try {
                            viewModel.saveTasteProfile(genres, origins, artists)
                            editing = false
                            notice = "Your taste is updated. Recommendations follow it now."
                        } catch (failure: Exception) {
                            error = failure.message ?: "Could not save your taste."
                        } finally {
                            busy = false
                        }
                    }
                }
            },
        )
    }
}

/** Create or edit a listener-defined smart playlist; rules are evaluated by the server. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SmartPlaylistEditorDialog(
    viewModel: JestyViewModel,
    initial: SmartPlaylistSummary?,
    onDismiss: () -> Unit,
    onSaved: (SmartPlaylistDetails) -> Unit,
    onDeleted: (String) -> Unit = {},
) {
    val existing = initial?.rules
    val profile = viewModel.tasteProfile
    var name by remember { mutableStateOf(initial?.name ?: "") }
    var genres by remember { mutableStateOf(existing?.genres?.toSet() ?: emptySet()) }
    var origins by remember { mutableStateOf(existing?.origins?.toSet() ?: emptySet()) }
    var artists by remember { mutableStateOf(existing?.artists?.toSet() ?: emptySet()) }
    var yearFrom by remember { mutableStateOf(existing?.yearFrom?.toString() ?: "") }
    var yearTo by remember { mutableStateOf(existing?.yearTo?.toString() ?: "") }
    var minRating by remember { mutableStateOf(existing?.minRating?.toString() ?: "") }
    var likedOnly by remember { mutableStateOf(existing?.likedOnly ?: false) }
    var unplayedOnly by remember { mutableStateOf(existing?.unplayedOnly ?: false) }
    var sort by remember { mutableStateOf(existing?.sort ?: "newest") }
    var artistQuery by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()

    LaunchedEffect(Unit) {
        if (viewModel.tasteProfile == null) viewModel.loadTasteProfile()
    }

    fun toggle(current: Set<String>, value: String): Set<String> =
        if (value in current) current - value else current + value

    fun parseYear(value: String): Int? {
        val parsed = value.trim().toIntOrNull() ?: return null
        return if (parsed in 1..3000) parsed else null
    }

    fun save() {
        if (busy || name.isBlank()) return
        busy = true
        error = null
        val rules = SmartPlaylistRules(
            genres = genres.toList(),
            origins = origins.toList(),
            artists = artists.toList(),
            yearFrom = parseYear(yearFrom),
            yearTo = parseYear(yearTo),
            minRating = minRating.toIntOrNull(),
            likedOnly = likedOnly,
            unplayedOnly = unplayedOnly,
            sort = sort,
        )
        scope.launch {
            try {
                val details = if (initial == null) {
                    viewModel.createSmartPlaylist(name.trim(), rules)
                } else {
                    viewModel.updateSmartPlaylist(initial.id, name.trim(), rules)
                }
                onSaved(details)
            } catch (failure: Exception) {
                error = failure.message ?: "Could not save this smart playlist."
            } finally {
                busy = false
            }
        }
    }

    fun remove() {
        val current = initial ?: return
        if (busy) return
        busy = true
        error = null
        scope.launch {
            try {
                viewModel.deleteSmartPlaylist(current.id)
                onDeleted(current.id)
            } catch (failure: Exception) {
                error = failure.message ?: "Could not delete this smart playlist."
            } finally {
                busy = false
            }
        }
    }

    val artistMatches = remember(profile?.availableArtists, artistQuery) {
        val query = artistQuery.trim().lowercase()
        val list = if (query.isEmpty()) {
            profile?.availableArtists.orEmpty()
        } else {
            profile?.availableArtists.orEmpty().filter { it.name.lowercase().contains(query) }
        }
        list.take(120)
    }

    Dialog(
        onDismissRequest = { if (!busy) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Surface(Modifier.fillMaxSize(), color = JestyColors.Background) {
            Column(Modifier.fillMaxSize()) {
                Row(
                    modifier = Modifier.fillMaxWidth().padding(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    IconButton(onClick = onDismiss, enabled = !busy) {
                        Icon(Icons.Default.Close, "Close smart playlist editor", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text(
                            if (initial == null) "New smart playlist" else "Edit smart playlist",
                            color = JestyColors.Text,
                            fontWeight = FontWeight.Bold,
                            fontSize = 20.sp,
                        )
                        Text(
                            "Rules are evaluated live, so the playlist updates itself as your library changes.",
                            color = JestyColors.Secondary,
                            fontSize = 12.sp,
                        )
                    }
                }
                HorizontalDivider(color = JestyColors.Line)

                Column(
                    modifier = Modifier
                        .weight(1f)
                        .verticalScroll(rememberScrollState())
                        .padding(horizontal = 16.dp, vertical = 12.dp),
                    verticalArrangement = Arrangement.spacedBy(14.dp),
                ) {
                    OutlinedTextField(
                        value = name,
                        onValueChange = { name = it },
                        modifier = Modifier.fillMaxWidth(),
                        label = { Text("Name") },
                        placeholder = { Text("For example: Sunday morning", color = JestyColors.Muted) },
                        singleLine = true,
                        shape = RoundedCornerShape(8.dp),
                        colors = fieldColors(),
                    )

                    if (profile == null) {
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            CircularProgressIndicator(color = JestyColors.Accent, modifier = Modifier.size(16.dp), strokeWidth = 2.dp)
                            Text("Loading your library tags…", color = JestyColors.Secondary, fontSize = 12.sp)
                        }
                    } else {
                        Text("Genres", color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                        if (profile.availableGenres.isEmpty()) {
                            Text("No genre tags in the library yet.", color = JestyColors.Secondary, fontSize = 12.sp)
                        } else {
                            FlowRow(
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                verticalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                profile.availableGenres.forEach { facet ->
                                    FacetChip(
                                        label = facet.label,
                                        count = facet.songCount,
                                        checked = facet.id in genres,
                                        onToggle = { genres = toggle(genres, facet.id) },
                                    )
                                }
                            }
                        }

                        Text("Languages & scenes", color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                        if (profile.availableOrigins.isEmpty()) {
                            Text("No language or scene tags yet.", color = JestyColors.Secondary, fontSize = 12.sp)
                        } else {
                            FlowRow(
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                verticalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                profile.availableOrigins.forEach { facet ->
                                    FacetChip(
                                        label = facet.label,
                                        count = facet.songCount,
                                        checked = facet.id in origins,
                                        onToggle = { origins = toggle(origins, facet.id) },
                                    )
                                }
                            }
                        }

                        Text("Artists", color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                        OutlinedTextField(
                            value = artistQuery,
                            onValueChange = { artistQuery = it },
                            modifier = Modifier.fillMaxWidth(),
                            placeholder = { Text("Search artists", color = JestyColors.Muted) },
                            singleLine = true,
                            shape = RoundedCornerShape(8.dp),
                            colors = fieldColors(),
                        )
                        if (artists.isNotEmpty()) {
                            Text(
                                "${artists.size} artist${if (artists.size == 1) "" else "s"} selected",
                                color = JestyColors.Secondary,
                                fontSize = 12.sp,
                            )
                        }
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            artistMatches.forEach { artist ->
                                FacetChip(
                                    label = artist.name,
                                    count = artist.songCount,
                                    checked = artist.name in artists,
                                    onToggle = { artists = toggle(artists, artist.name) },
                                )
                            }
                        }
                    }

                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedTextField(
                            value = yearFrom,
                            onValueChange = { value -> yearFrom = value.filter { it.isDigit() }.take(4) },
                            modifier = Modifier.weight(1f),
                            label = { Text("From year") },
                            placeholder = { Text("Any", color = JestyColors.Muted) },
                            singleLine = true,
                            shape = RoundedCornerShape(8.dp),
                            colors = fieldColors(),
                        )
                        OutlinedTextField(
                            value = yearTo,
                            onValueChange = { value -> yearTo = value.filter { it.isDigit() }.take(4) },
                            modifier = Modifier.weight(1f),
                            label = { Text("To year") },
                            placeholder = { Text("Any", color = JestyColors.Muted) },
                            singleLine = true,
                            shape = RoundedCornerShape(8.dp),
                            colors = fieldColors(),
                        )
                    }

                    Text("Minimum rating", color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        listOf("" to "Any", "1" to "1★+", "2" to "2★+", "3" to "3★+", "4" to "4★+", "5" to "5★")
                            .forEach { (value, label) ->
                                PillButton(
                                    text = label,
                                    secondary = minRating != value,
                                    onClick = { minRating = value },
                                )
                            }
                    }

                    Text("Order", color = JestyColors.Text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        listOf(
                            "newest" to "Recently added",
                            "title" to "Title A–Z",
                            "artist" to "Artist A–Z",
                            "year" to "Newest year",
                            "rating" to "Highest rated",
                        ).forEach { (value, label) ->
                            PillButton(
                                text = label,
                                secondary = sort != value,
                                onClick = { sort = value },
                            )
                        }
                    }

                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text("Only songs I liked", color = JestyColors.Text, fontSize = 14.sp)
                        }
                        Switch(
                            checked = likedOnly,
                            onCheckedChange = { likedOnly = it },
                            colors = SwitchDefaults.colors(
                                checkedThumbColor = Color.White,
                                checkedTrackColor = JestyColors.Accent,
                            ),
                        )
                    }
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text("Only songs I have not played yet", color = JestyColors.Text, fontSize = 14.sp)
                        }
                        Switch(
                            checked = unplayedOnly,
                            onCheckedChange = { unplayedOnly = it },
                            colors = SwitchDefaults.colors(
                                checkedThumbColor = Color.White,
                                checkedTrackColor = JestyColors.Accent,
                            ),
                        )
                    }
                }

                ErrorNote(error)
                HorizontalDivider(color = JestyColors.Line)
                Row(
                    modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    if (initial?.custom == true) {
                        TextButton(onClick = { remove() }, enabled = !busy) {
                            Text("Delete", color = JestyColors.Accent)
                        }
                    }
                    Spacer(Modifier.weight(1f))
                    PillButton(
                        text = "Cancel",
                        secondary = true,
                        enabled = !busy,
                        onClick = onDismiss,
                    )
                    PillButton(
                        text = if (busy) "Saving…" else if (initial == null) "Create smart playlist" else "Save changes",
                        enabled = !busy && name.isNotBlank(),
                        onClick = { save() },
                    )
                }
            }
        }
    }
}
