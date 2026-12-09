package com.xoeris.himagine

import android.content.Intent
import android.os.Bundle
import android.widget.LinearLayout
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import com.google.android.material.button.MaterialButton

class HubActivity : AppCompatActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_hub)

        findViewById<MaterialButton>(R.id.btnNewProject).setOnClickListener {
            openEditor("New Mobile Cut")
        }

        val list = findViewById<LinearLayout>(R.id.recentList)
        listOf(
            "Voltrix Launch Reel (9:16 · 60fps)",
            "Cinema Color Study (4K · 24fps)",
            "Speed-Ramp Motion Draft (1080p · 60fps)"
        ).forEach { title ->
            val card = TextView(this).apply {
                text = title
                textSize = 14f
                setTextColor(ContextCompat.getColor(context, R.color.md_theme_dark_onSurface))
                setBackgroundColor(ContextCompat.getColor(context, R.color.md_theme_dark_surfaceVariant))
                setPadding(32, 30, 32, 30)
                setOnClickListener { openEditor(title) }
            }
            val lp = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = 20 }
            list.addView(card, lp)
        }
    }

    private fun openEditor(projectName: String) {
        startActivity(Intent(this, EditorActivity::class.java).putExtra("project_name", projectName))
    }
}
