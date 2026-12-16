package com.jesty.android

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties

data class LyricLine(val time: Double, val text: String)

object LyricsParser {
    fun parse(input: String): List<LyricLine> {
        val parsed = mutableListOf<Pair<Double, String>>()
        var offset = 0.0
        for (rawLine in input.split("\n")) {
            var line = rawLine.trim()
            if (line.isEmpty()) continue
            if (line.lowercase().startsWith("[offset:")) {
                val close = line.indexOf(']')
                if (close > 8) {
                    offset = (line.substring(8, close).trim().toDoubleOrNull() ?: 0.0) / 1000.0
                }
                continue
            }
            val times = mutableListOf<Double>()
            while (line.startsWith("[") && line.contains("]")) {
                val close = line.indexOf(']')
                val tag = line.substring(1, close)
                val time = timestamp(tag) ?: break
                times.add(time)
                line = line.substring(close + 1).trim()
            }
            if (times.isEmpty()) continue
            val text = line.replace(Regex("<[^>]+>"), "").trim()
            val adjusted = times.map { (it + offset).coerceAtLeast(0.0) to text }
            parsed.addAll(adjusted)
        }
        return parsed.sortedBy { it.first }.map { LyricLine(it.first, it.second) }
    }

    private fun timestamp(tag: String): Double? {
        val parts = tag.split(":", limit = 2)
        if (parts.size != 2) return null
        val minutes = parts[0].trim().toDoubleOrNull() ?: return null
        val secondsPart = parts[1].replace(',', '.')
        val pieces = secondsPart.split(".", limit = 2)
        val seconds = pieces[0].trim().toDoubleOrNull() ?: return null
        var fraction = 0.0
        if (pieces.size == 2) {
            val digits = pieces[1].take(3)
            fraction = (digits.toDoubleOrNull() ?: 0.0) / Math.pow(10.0, digits.length.toDouble())
        }
        return minutes * 60 + seconds + fraction
    }
}

@Composable
fun LyricsDialog(viewModel: JestyViewModel, song: Song, onDismiss: () -> Unit) {
    var loading by remember(song.id) { mutableStateOf(true) }
    var lyrics by remember(song.id) { mutableStateOf<SongLyrics?>(null) }
    val lines = remember(song.id, lyrics) { lyrics?.syncedLyrics?.let(LyricsParser::parse).orEmpty() }
    val player = viewModel.player
    val activeIndex = if (lines.isEmpty()) -1 else lines.indexOfLast { it.time <= player.position + 0.2 }

    LaunchedEffect(song.id) {
        loading = true
        lyrics = viewModel.fetchLyrics(song.id)
        loading = false
    }

    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Surface(Modifier.fillMaxSize(), color = JestyColors.Background) {
            Column(Modifier.fillMaxSize().padding(16.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onDismiss) {
                        Icon(Icons.Default.Close, "Close lyrics", tint = JestyColors.Text)
                    }
                    Column(Modifier.weight(1f)) {
                        Text("Lyrics", color = JestyColors.Text, fontWeight = FontWeight.Bold, fontSize = 20.sp)
                        Text(song.title, color = JestyColors.Secondary, fontSize = 12.sp, maxLines = 1)
                    }
                }
                Spacer(Modifier.height(12.dp))
                when {
                    loading -> Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                        CircularProgressIndicator(color = JestyColors.Accent)
                    }
                    lyrics?.instrumental == true -> Text(
                        "Instrumental track",
                        color = JestyColors.Muted,
                        fontSize = 13.sp,
                        modifier = Modifier.padding(16.dp),
                    )
                    lines.isEmpty() && !lyrics?.plainLyrics.isNullOrBlank() -> Column(
                        modifier = Modifier.fillMaxSize().verticalScroll(rememberScrollState()),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Text(lyrics?.plainLyrics ?: "", color = JestyColors.Secondary, fontSize = 14.sp, lineHeight = 21.sp)
                    }
                    lines.isEmpty() -> Text(
                        "No lyrics available for this song yet.",
                        color = JestyColors.Muted,
                        fontSize = 13.sp,
                        modifier = Modifier.padding(16.dp),
                    )
                    else -> Column(
                        modifier = Modifier.fillMaxSize().verticalScroll(rememberScrollState()),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        lines.forEachIndexed { index, line ->
                            val active = index == activeIndex
                            Text(
                                text = line.text.ifEmpty { " " },
                                color = if (active) JestyColors.Text else JestyColors.Muted,
                                fontSize = if (active) 18.sp else 16.sp,
                                fontWeight = if (active) FontWeight.Bold else FontWeight.Normal,
                                modifier = Modifier.fillMaxWidth(),
                                textAlign = TextAlign.Start,
                            )
                        }
                    }
                }
            }
        }
    }
}
