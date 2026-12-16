package com.jesty.android

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.lifecycle.viewmodel.compose.viewModel

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            JestyTheme {
                val viewModel: JestyViewModel = viewModel()
                JestyRoot(viewModel)
            }
        }
    }
}
