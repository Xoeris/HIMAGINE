package com.xoeris.himagine

import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.widget.FrameLayout
import android.widget.GridLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.updatePadding

/** Home screen in the XIME (Xoeris) style: dark surfaces, gold accents, glass cards. */
class HubActivity : AppCompatActivity() {

    private data class Recent(val title: String, val tag: String, val colors: IntArray)
    private data class Tool(val label: String, val icon: Int)
    private data class Tab(val label: String, val icon: Int)

    private val gold = Color.parseColor("#FFD600")

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        setContentView(R.layout.activity_hub)

        val topBar = findViewById<View>(R.id.topBar)
        val nav = findViewById<LinearLayout>(R.id.bottomNav)
        ViewCompat.setOnApplyWindowInsetsListener(findViewById(android.R.id.content)) { _, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars())
            (topBar.layoutParams as LinearLayout.LayoutParams).topMargin = bars.top + dp(12)
            topBar.requestLayout()
            nav.updatePadding(bottom = bars.bottom + dp(10))
            insets
        }

        findViewById<View>(R.id.btnNewProject).setOnClickListener { openEditor("New Mobile Cut") }
        findViewById<View>(R.id.btnGetStarted).setOnClickListener { openEditor("New Mobile Cut") }
        findViewById<View>(R.id.btnEditPhoto).setOnClickListener { openEditor("Photo Edit") }
        findViewById<View>(R.id.btnImport).setOnClickListener { soon("Import") }
        findViewById<View>(R.id.btnSearch).setOnClickListener { soon("Search") }

        buildRecents(findViewById(R.id.recentList))
        buildTools(findViewById(R.id.toolsGrid))
        buildNav(nav)
    }

    private fun buildRecents(list: LinearLayout) {
        val recents = listOf(
            Recent("Voltrix Launch", "9:16 · 60", intArrayOf(0xFF3A2A05.toInt(), 0xFF0F0F0F.toInt())),
            Recent("Color Study", "4K · 24", intArrayOf(0xFF0E3A40.toInt(), 0xFF0F0F0F.toInt())),
            Recent("Speed Ramp", "1080p · 60", intArrayOf(0xFF40200E.toInt(), 0xFF0F0F0F.toInt())),
        )
        val size = dp(92)
        recents.forEach { r ->
            val tile = FrameLayout(this).apply {
                background = GradientDrawable(GradientDrawable.Orientation.TL_BR, r.colors).apply {
                    cornerRadius = dp(18).toFloat(); setStroke(dp(1), 0x1AFFFFFF)
                }
                clipToOutline = true
                setOnClickListener { openEditor(r.title) }
            }
            tile.addView(TextView(this).apply {
                text = r.tag; textSize = 10f; setTextColor(0xB3FFFFFF.toInt())
            }, FrameLayout.LayoutParams(-2, -2, Gravity.TOP or Gravity.START).apply { setMargins(dp(10), dp(8), 0, 0) })
            tile.addView(TextView(this).apply {
                text = "✂ ${r.title}"; textSize = 12f; setTextColor(Color.WHITE); maxLines = 1
            }, FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM or Gravity.START).apply { setMargins(dp(10), 0, dp(6), dp(9)) })
            list.addView(tile, LinearLayout.LayoutParams(size, size).apply { marginEnd = dp(10) })
        }
        repeat(2) {
            list.addView(View(this).apply { setBackgroundResource(R.drawable.bg_recent_tile); alpha = 0.6f },
                LinearLayout.LayoutParams(size, size).apply { marginEnd = dp(10) })
        }
    }

    private fun buildTools(grid: GridLayout) {
        listOf(
            Tool("AutoCut", R.drawable.xoeris_movies),
            Tool("Color grade", R.drawable.xoeris_tune),
            Tool("Speed ramp", R.drawable.xoeris_slow_motion_video),
            Tool("Photo tools", R.drawable.xoeris_pictures),
            Tool("Motion FX", R.drawable.xoeris_ai_sparkle),
            Tool("Shoot and record", R.drawable.xoeris_dcim),
            Tool("Auto enhance", R.drawable.xoeris_filter),
            Tool("Cover maker", R.drawable.xoeris_image_album),
            Tool("Voiceover", R.drawable.xoeris_mic),
            Tool("Music", R.drawable.xoeris_music),
            Tool("Transitions", R.drawable.xoeris_fade),
            Tool("Audio mixer", R.drawable.xoeris_equalizer),
        ).forEach { t ->
            val cell = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                gravity = Gravity.CENTER_HORIZONTAL
                setPadding(dp(4), dp(14), dp(4), dp(14))
                background = rippleBg()
                setOnClickListener { if (t.label == "Color grade" || t.label == "Speed ramp") openEditor(t.label) else soon(t.label) }
            }
            cell.addView(ImageView(this).apply {
                setImageResource(t.icon); imageTintList = ColorStateList.valueOf(gold)
            }, LinearLayout.LayoutParams(dp(30), dp(30)))
            cell.addView(TextView(this).apply {
                text = t.label; textSize = 14f; setTextColor(0xF2FFFFFF.toInt()); gravity = Gravity.CENTER
            }, LinearLayout.LayoutParams(-2, -2).apply { topMargin = dp(10) })
            grid.addView(cell, GridLayout.LayoutParams(GridLayout.spec(GridLayout.UNDEFINED), GridLayout.spec(GridLayout.UNDEFINED, 1f)).apply { width = 0 })
        }
    }

    private fun buildNav(nav: LinearLayout) {
        val tabs = listOf(
            Tab("Edit", R.drawable.xoeris_edit),
            Tab("Templates", R.drawable.xoeris_dashboard),
            Tab("Effects", R.drawable.xoeris_ai_sparkle),
            Tab("Projects", R.drawable.xoeris_library),
            Tab("Inbox", R.drawable.xoeris_bell_outline),
            Tab("Me", R.drawable.xoeris_person),
        )
        tabs.forEachIndexed { i, tab ->
            val selected = i == 0
            val color = if (selected) gold else 0x80FFFFFF.toInt()
            val item = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                gravity = Gravity.CENTER
                background = rippleBg()
                setOnClickListener { if (!selected) soon(tab.label) }
            }
            item.addView(ImageView(this).apply { setImageResource(tab.icon); imageTintList = ColorStateList.valueOf(color) },
                LinearLayout.LayoutParams(dp(24), dp(24)))
            item.addView(TextView(this).apply {
                text = tab.label; textSize = 11f; setTextColor(color)
                if (selected) setTypeface(typeface, android.graphics.Typeface.BOLD)
            }, LinearLayout.LayoutParams(-2, -2).apply { topMargin = dp(3) })
            nav.addView(item, LinearLayout.LayoutParams(0, -2, 1f))
        }
    }

    private fun rippleBg() = TypedValue().let {
        theme.resolveAttribute(android.R.attr.selectableItemBackgroundBorderless, it, true)
        getDrawable(it.resourceId)
    }

    private fun soon(what: String) = Toast.makeText(this, "$what is coming soon", Toast.LENGTH_SHORT).show()

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    private fun openEditor(projectName: String) {
        startActivity(Intent(this, EditorActivity::class.java).putExtra("project_name", projectName))
    }
}
