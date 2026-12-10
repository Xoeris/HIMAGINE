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
import xime.ui.menu.FooterMenu
import xime.ui.menu.HeaderMenu

/** Home screen in the XIME (Xoeris) style: dark surfaces, gold accents, glass cards. */
class HubActivity : AppCompatActivity() {

    private data class Recent(val title: String, val tag: String, val colors: IntArray)
    private data class Tool(val label: String, val icon: Int)

    private val gold = Color.parseColor("#FFD600")

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        setContentView(R.layout.activity_hub)

        header = findViewById(R.id.headerAction)
        footer = findViewById(R.id.bottom_navigation)
        val root = findViewById<View>(R.id.main_root_container)
        val bottom = findViewById<View>(R.id.staticBottomContainer)
        val kicker = findViewById<View>(R.id.heroKicker)
        ViewCompat.setOnApplyWindowInsetsListener(root) { _, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars())
            bottom.updatePadding(left = bars.left, right = bars.right, bottom = bars.bottom)
            // The hero runs under the glass header; only its text clears it.
            (kicker.layoutParams as LinearLayout.LayoutParams).topMargin = bars.top + dp(190)
            kicker.requestLayout()
            WindowInsetsCompat.CONSUMED
        }

        header.setTitle("HIMAGINE")
        footer.setSelectedItemId(R.id.nav_edit)
        footer.setOnItemSelectedListener { item ->
            if (item.itemId == R.id.nav_projects) openEditor("Projects")
            else if (item.itemId != R.id.nav_edit) soon(item.title.toString())
            true
        }
        refreshGlassBlur()

        findViewById<View>(R.id.btnNewProject).setOnClickListener { openEditor("New Mobile Cut") }
        findViewById<View>(R.id.btnGetStarted).setOnClickListener { openEditor("New Mobile Cut") }
        findViewById<View>(R.id.btnEditPhoto).setOnClickListener { openEditor("Photo Edit") }

        buildRecents(findViewById(R.id.recentList))
        buildTools(findViewById(R.id.toolsGrid))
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

    private lateinit var header: HeaderMenu
    private lateinit var footer: FooterMenu

    override fun onResume() {
        super.onResume()
        refreshGlassBlur()
    }

    private fun refreshGlassBlur() {
        val target = findViewById<View>(R.id.main_layout) ?: return
        header.setBlurRootView(target); header.refreshImmediately()
        footer.setBlurRootView(target); footer.refreshImmediately()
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
