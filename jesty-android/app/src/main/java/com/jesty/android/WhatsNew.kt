package com.jesty.android

import android.content.Context
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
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
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.ChevronRight
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Shuffle
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties

data class WhatsNewFeature(
    val icon: ImageVector,
    val title: String,
    val detail: String,
)

/// Version bookkeeping for the once-per-update welcome card. It is shown the
/// first time a newly installed build reaches the main screen, then stays out
/// of the way until the version changes again.
object WhatsNew {
    private const val SeenVersionKey = "whatsNewSeenVersion"

    val features = listOf(
        WhatsNewFeature(
            Icons.Default.AutoAwesome,
            "Recommendations that learn your mood",
            "Jesty follows what you play now, keeps scenes like Romanian and Latin together, and never brings back hidden artists.",
        ),
        WhatsNewFeature(
            Icons.Default.Shuffle,
            "Smoother crossfade",
            "The next track takes over as soon as the blend starts. Skip during the fade and it moves straight to the one after.",
        ),
        WhatsNewFeature(
            Icons.Default.Search,
            "Faster search on mobile",
            "Instant results even when your library has thousands of songs.",
        ),
        WhatsNewFeature(
            Icons.Default.Delete,
            "Clean up from albums",
            "Long-press a song on your phone or right-click it on desktop to delete it.",
        ),
    )

    fun pendingVersion(context: Context): String? {
        val version = BuildConfig.VERSION_NAME.trim().removePrefix("v").removePrefix("V")
        if (version.isEmpty() || version == "0.0.0") return null
        val prefs = context.applicationContext.getSharedPreferences("jesty", Context.MODE_PRIVATE)
        return if (prefs.getString(SeenVersionKey, null) == version) null else version
    }

    fun markSeen(context: Context, version: String) {
        context.applicationContext
            .getSharedPreferences("jesty", Context.MODE_PRIVATE)
            .edit()
            .putString(SeenVersionKey, version)
            .apply()
    }
}

@Composable
fun WhatsNewDialog(version: String, onDismiss: () -> Unit) {
    val cardInteraction = remember { MutableInteractionSource() }
    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false),
    ) {
        Box(
            modifier = Modifier
                .fillMaxSize()
                .background(Color.Black.copy(alpha = 0.62f))
                .clickable(
                    interactionSource = remember { MutableInteractionSource() },
                    indication = null,
                    onClick = onDismiss,
                )
                .padding(horizontal = 20.dp, vertical = 24.dp),
            contentAlignment = Alignment.Center,
        ) {
            Surface(
                modifier = Modifier
                    .fillMaxWidth()
                    .widthIn(max = 420.dp)
                    .clip(RoundedCornerShape(24.dp))
                    .clickable(
                        interactionSource = cardInteraction,
                        indication = null,
                        onClick = {},
                    ),
                shape = RoundedCornerShape(24.dp),
                color = JestyColors.SurfaceElevated,
                border = BorderStroke(1.dp, JestyColors.Line),
                shadowElevation = 22.dp,
            ) {
                Column(modifier = Modifier.fillMaxWidth()) {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .background(
                                Brush.linearGradient(
                                    colors = listOf(
                                        JestyColors.Accent.copy(alpha = 0.26f),
                                        JestyColors.Accent.copy(alpha = 0.05f),
                                        Color.Transparent,
                                    ),
                                    start = Offset.Zero,
                                    end = Offset(620f, 320f),
                                ),
                            ),
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(top = 22.dp, bottom = 16.dp)
                                .padding(horizontal = 20.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(58.dp)
                                    .clip(CircleShape)
                                    .background(JestyColors.Accent.copy(alpha = 0.14f))
                                    .border(1.dp, JestyColors.Accent.copy(alpha = 0.3f), CircleShape),
                                contentAlignment = Alignment.Center,
                            ) {
                                Icon(
                                    Icons.Default.MusicNote,
                                    contentDescription = null,
                                    tint = JestyColors.Accent,
                                    modifier = Modifier.size(28.dp),
                                )
                            }
                            Spacer(Modifier.height(10.dp))
                            Text(
                                text = "WHAT'S NEW",
                                color = JestyColors.Accent,
                                fontSize = 11.sp,
                                fontWeight = FontWeight.ExtraBold,
                                letterSpacing = 1.7.sp,
                            )
                            Spacer(Modifier.height(4.dp))
                            Text(
                                text = "Fresh in Jesty",
                                color = JestyColors.Text,
                                fontSize = 23.sp,
                                fontWeight = FontWeight.Bold,
                                letterSpacing = (-0.4).sp,
                            )
                            Spacer(Modifier.height(7.dp))
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.Center,
                            ) {
                                Text(
                                    text = "A few new touches in this update",
                                    color = JestyColors.Secondary,
                                    fontSize = 12.sp,
                                )
                                Spacer(Modifier.width(7.dp))
                                Text(
                                    text = "v$version",
                                    color = JestyColors.Accent,
                                    fontSize = 10.sp,
                                    fontWeight = FontWeight.Bold,
                                    modifier = Modifier
                                        .clip(RoundedCornerShape(50))
                                        .background(JestyColors.Accent.copy(alpha = 0.14f))
                                        .padding(horizontal = 8.dp, vertical = 3.dp),
                                )
                            }
                        }
                        IconButton(
                            onClick = onDismiss,
                            modifier = Modifier.align(Alignment.TopEnd).padding(8.dp),
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(28.dp)
                                    .clip(CircleShape)
                                    .background(JestyColors.Text.copy(alpha = 0.06f)),
                                contentAlignment = Alignment.Center,
                            ) {
                                Icon(
                                    Icons.Default.Close,
                                    contentDescription = "Close what's new",
                                    tint = JestyColors.Secondary,
                                    modifier = Modifier.size(15.dp),
                                )
                            }
                        }
                    }

                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 14.dp),
                        verticalArrangement = Arrangement.spacedBy(2.dp),
                    ) {
                        WhatsNew.features.forEach { feature ->
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(vertical = 6.dp, horizontal = 6.dp),
                                horizontalArrangement = Arrangement.spacedBy(12.dp),
                                verticalAlignment = Alignment.Top,
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(36.dp)
                                        .clip(RoundedCornerShape(11.dp))
                                        .background(JestyColors.Accent.copy(alpha = 0.13f)),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    Icon(
                                        feature.icon,
                                        contentDescription = null,
                                        tint = JestyColors.Accent,
                                        modifier = Modifier.size(18.dp),
                                    )
                                }
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(
                                        text = feature.title,
                                        color = JestyColors.Text,
                                        fontSize = 13.5.sp,
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                    Spacer(Modifier.height(2.dp))
                                    Text(
                                        text = feature.detail,
                                        color = JestyColors.Secondary,
                                        fontSize = 12.sp,
                                        lineHeight = 16.sp,
                                    )
                                }
                            }
                        }
                    }

                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(start = 20.dp, end = 20.dp, top = 12.dp, bottom = 20.dp)
                            .height(46.dp)
                            .clip(RoundedCornerShape(14.dp))
                            .background(
                                Brush.linearGradient(
                                    colors = listOf(
                                        JestyColors.Accent,
                                        Color(0xFFFF5B52),
                                    ),
                                ),
                            )
                            .clickable(onClick = onDismiss),
                        contentAlignment = Alignment.Center,
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.Center,
                        ) {
                            Text(
                                text = "Start listening",
                                color = Color.White,
                                fontSize = 14.sp,
                                fontWeight = FontWeight.SemiBold,
                            )
                            Spacer(Modifier.width(4.dp))
                            Icon(
                                Icons.Default.ChevronRight,
                                contentDescription = null,
                                tint = Color.White,
                                modifier = Modifier.size(18.dp),
                            )
                        }
                    }
                }
            }
        }
    }
}
