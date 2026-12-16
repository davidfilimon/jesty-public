package com.jesty.android

import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

object JestyColors {
    val Background = Color(0xFF121214)
    val Surface = Color(0xFF1C1C20)
    val SurfaceElevated = Color(0xFF232328)
    val Accent = Color(0xFFFA243C)
    val Success = Color(0xFF35C759)
    val Text = Color(0xFFF5F5F7)
    val Secondary = Color(0xFFA1A1AA)
    val Muted = Color(0xFF6E6E77)
    val Line = Color.White.copy(alpha = 0.08f)
    val Star = Color(0xFFF5B642)
    val SwipeQueue = Color(0xFF35C759)
    val SwipeNext = Color(0xFF7B61FF)
}

@Composable
fun JestyTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = darkColorScheme(
            primary = JestyColors.Accent,
            onPrimary = Color.White,
            background = JestyColors.Background,
            onBackground = JestyColors.Text,
            surface = JestyColors.Surface,
            onSurface = JestyColors.Text,
            surfaceVariant = JestyColors.SurfaceElevated,
            onSurfaceVariant = JestyColors.Secondary,
            secondary = JestyColors.Accent,
            onSecondary = Color.White,
            outline = JestyColors.Line,
            error = JestyColors.Accent,
            onError = Color.White,
        ),
        shapes = Shapes(
            extraSmall = RoundedCornerShape(10),
            small = RoundedCornerShape(12),
            medium = RoundedCornerShape(14),
            large = RoundedCornerShape(18),
            extraLarge = RoundedCornerShape(24),
        ),
        content = content,
    )
}
