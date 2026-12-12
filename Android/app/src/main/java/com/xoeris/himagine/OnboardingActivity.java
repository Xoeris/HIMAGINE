package com.xoeris.himagine;

import android.app.Activity;

import java.util.Arrays;
import java.util.List;

import xime.ui.onboarding.XoerisGuideActivity;

/** HIMAGINE's first run: 6 pages, with each permission asked from the page that explains it. */
public class OnboardingActivity extends XoerisGuideActivity {
    @Override
    protected int accent() {
        return 0xFFB388FF;
    }

    @Override
    protected Class<? extends Activity> home() {
        return HubActivity.class;
    }

    @Override
    protected List<Page> pages() {
        return Arrays.asList(
                new Page(TIMELINE, "Welcome to HIMAGINE",
                        "Cut, layer and finish videos on your phone."),
                new Page(TIMELINE, "A real timeline",
                        "Trim, split and stack clips, text and effects."),
                new Page(GRID, "Effects with previews",
                        "See each look before you apply it."),
                new Page(WAVE, "Sound that fits",
                        "Add music, adjust levels and record a voice-over."),
                Page.ask(MICROPHONE, "Record voice-overs",
                        "The microphone is used only while you record. You can also allow it later."),
                new Page(DONE, "Make something",
                        "Export when it looks right."));
    }
}
