package com.xoeris.himagine

import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.BitmapFactory
import android.graphics.Color
import android.os.Bundle
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.GridLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import androidx.core.widget.NestedScrollView
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.updatePadding
import xime.animation.CardMorpher
import xime.ui.menu.FooterMenu
import xime.studio.ProjectStore
import xime.ui.menu.HeaderMenu
import java.io.File

/** Home screen in the XIME (Xoeris) style: dark surfaces, gold accents, glass cards. */
class HubActivity : AppCompatActivity() {

    private data class Tool(val label: String, val icon: Int)

    private val gold = Color.parseColor("#38BDF8")
    private val store by lazy { ProjectStore(File(filesDir, "projects")) }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (!xime.ui.onboarding.XoerisGuideActivity.seen(this)) {
            startActivity(android.content.Intent(this, OnboardingActivity::class.java))
            finish()
            return
        }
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
            val scroll = findViewById<NestedScrollView>(R.id.homeScroll)
            when (item.itemId) {
                R.id.nav_projects -> scroll.smoothScrollTo(0, findViewById<View>(R.id.projectSections).top)
                R.id.nav_edit -> scroll.smoothScrollTo(0, 0)
                R.id.nav_me -> showSettings()
                else -> soon(item.title.toString())
            }
            true
        }
        refreshGlassBlur()

        findViewById<View>(R.id.btnNewProject).setOnClickListener { openEditor(it, null, 28) }
        findViewById<View>(R.id.btnGetStarted).setOnClickListener { openEditor(it, null, 12) }
        findViewById<View>(R.id.btnEditPhoto).setOnClickListener { soon("Photo editing") }

        buildTools(findViewById(R.id.toolsGrid))
    }

    /** Fills the Drafts and Projects rows from what is saved on this phone. */
    private fun buildProjects() {
        val all = store.list().mapNotNull { id ->
            store.load(id)?.let { Project.fromJson(it) }?.let { id to it }
        }
        fill(R.id.draftsTitle, R.id.draftsRow, R.id.draftList, all.filter { !it.second.saved })
        fill(R.id.projectsTitle, R.id.projectsRow, R.id.projectList, all.filter { it.second.saved })
        findViewById<View>(R.id.noProjects).visibility = if (all.isEmpty()) View.VISIBLE else View.GONE
    }

    private fun fill(titleId: Int, rowId: Int, listId: Int, projects: List<Pair<String, Project>>) {
        val visibility = if (projects.isEmpty()) View.GONE else View.VISIBLE
        findViewById<View>(titleId).visibility = visibility
        findViewById<View>(rowId).visibility = visibility
        val list = findViewById<LinearLayout>(listId)
        list.removeAllViews()
        val size = dp(112)
        for ((id, project) in projects) {
            val tile = FrameLayout(this).apply {
                setBackgroundResource(R.drawable.bg_recent_tile)
                clipToOutline = true
                setOnClickListener { openEditor(this, id, 16) }
                setOnLongClickListener { projectMenu(id, project); true }
            }
            BitmapFactory.decodeFile(store.thumbnail(id).path)?.let { picture ->
                tile.addView(ImageView(this).apply { setImageBitmap(picture); scaleType = ImageView.ScaleType.CENTER_CROP },
                    FrameLayout.LayoutParams(-1, -1))
            }
            tile.addView(label(TimelineView.formatMs(project.timeline.totalMs), 10f),
                FrameLayout.LayoutParams(-2, -2, Gravity.TOP or Gravity.START).apply { setMargins(dp(10), dp(8), 0, 0) })
            tile.addView(label(project.name, 12f),
                FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM or Gravity.START).apply { setMargins(dp(10), 0, dp(6), dp(9)) })
            list.addView(tile, LinearLayout.LayoutParams(size, size).apply { marginEnd = dp(10) })
        }
    }

    private fun label(value: String, size: Float) = TextView(this).apply {
        text = value; textSize = size; setTextColor(Color.WHITE); maxLines = 1
        ellipsize = TextUtils.TruncateAt.END
        setShadowLayer(4f, 0f, 1f, Color.BLACK)
    }

    private fun projectMenu(id: String, project: Project) {
        Sheet(this, project.name)
            .button("Delete") { delete(id, project) }
            .button("Rename", primary = true) { rename(id, project) }
            .show()
    }

    private fun rename(id: String, project: Project) {
        val input = EditText(this).apply {
            setText(project.name); setSelectAllOnFocus(true); isSingleLine = true; setTextColor(Color.WHITE)
        }
        Sheet(this, "Rename")
            .content(input)
            .button("Cancel")
            .button("OK", primary = true) {
                val name = input.text.toString().trim()
                if (name.isNotEmpty()) {
                    store.save(id, project.copy(name = name).toJson())
                    buildProjects()
                }
            }
            .show()
    }

    private fun delete(id: String, project: Project) {
        Sheet(this, "Delete ${project.name}?")
            .message("The project and its voiceovers are removed. Your videos and music stay on the phone.")
            .button("Cancel")
            .button("Delete", primary = true) { store.delete(id); buildProjects() }
            .show()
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
                setOnClickListener { soon(t.label) }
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
        buildProjects()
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

    private fun showSettings() {
        val row = android.widget.Switch(this).apply {
            text = "Splash screen"
            textSize = 16f
            isChecked = xime.ui.onboarding.IconSplash.enabled(this@HubActivity)
            setPadding(dp(24), dp(20), dp(24), dp(12))
            setOnCheckedChangeListener { _, on -> xime.ui.onboarding.IconSplash.setEnabled(this@HubActivity, on) }
        }
        android.app.AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
            .setTitle("Settings")
            .setView(row)
            .setPositiveButton(android.R.string.ok, null)
            .setOnDismissListener { footer.setSelectedItemId(R.id.nav_edit) }
            .show()
    }

    private fun soon(what: String) = Toast.makeText(this, "$what is coming soon", Toast.LENGTH_SHORT).show()

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    /** Opens a saved project or draft, or a new one when [projectId] is null. */
    /** Opens the editor by morphing [from], a card with corners of [radiusDp], into the whole screen. */
    private fun openEditor(from: View, projectId: String?, radiusDp: Int) {
        val intent = Intent(this, EditorActivity::class.java).putExtra("project_id", projectId)
        CardMorpher.open(this, from, intent, CardMorpher.Options().setCornerRadiusPx(dp(radiusDp).toFloat()))
    }
}
