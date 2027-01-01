package com.jesty.android

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.viewModels

class MainActivity : ComponentActivity() {
    private val viewModel: JestyViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (Build.VERSION.SDK_INT >= 33
            && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        }
        handleConnectIntent(intent)
        setContent {
            JestyTheme {
                JestyRoot(viewModel)
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleConnectIntent(intent)
    }

    override fun onResume() {
        super.onResume()
        // The server watches the music folder itself; a light meta check picks
        // up new tracks or metadata changes without reloading unchanged data.
        viewModel.refreshLibraryIfChanged()
        // Retry a Radio DJ status probe that failed at launch.
        viewModel.ensureRadioDjStatus()
        // Continue an update that waited for the install-permission toggle.
        viewModel.resumePendingUpdate()
    }

    private fun handleConnectIntent(intent: Intent?) {
        val data = intent?.data ?: return
        if (data.scheme?.lowercase() == "jesty" && data.host?.lowercase() == "connect") {
            val url = data.getQueryParameter("url")
            val invite = data.getQueryParameter("invite")
            if (!url.isNullOrBlank()) {
                viewModel.applyConnectUrl(url, invite)
            }
        }
    }
}
