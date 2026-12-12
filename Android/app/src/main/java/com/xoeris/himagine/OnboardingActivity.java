package com.xoeris.himagine;

import android.content.Intent;
import android.graphics.Typeface;

import java.util.Arrays;
import java.util.List;

import xime.ui.onboarding.GuideScreen;
import xime.ui.onboarding.GuideScreen;
import xime.ui.onboarding.GuideScreen;
import xime.ui.onboarding.XoerisGuideActivity;

/** HIMAGINE's first run: 6 pages in HIMAGINE's own shapes, permissions asked from the page that explains them. */
public class OnboardingActivity extends XoerisGuideActivity {
    @Override
    protected int accent() {
        return 0xFFB388FF;
    }

    @Override
    protected Look look() {
        return new Look(Edge.FILM, Marks.FRAMES, 8, Typeface.create("sans-serif-condensed", Typeface.NORMAL), 0xFF1A1722);
    }

    @Override
    protected Intent next() {
        return new Intent(this, com.xoeris.himagine.HubActivity.class);
    }

    @Override
    protected List<Page> pages() {
        return Arrays.asList(
                new Page("Welcome to HIMAGINE",
                        "Cut, layer and finish videos on your phone."),
                new Page("A real timeline",
                        "Trim, split and stack clips, text and effects."),
                new Page("Effects with previews",
                        "See each look before you apply it."),
                new Page("Sound that fits",
                        "Add music, adjust levels and record a voice-over."),
                Page.ask(MICROPHONE, "Record voice-overs",
                        "The microphone is used only while you record. You can also allow it later."),
                new Page("Make something",
                        "Export when it looks right."));
    }

    @Override
    protected void draw(GuideScreen s, int page) {
        switch (page) {
            case 0:
                s.video(5, "My first edit  •  00:12");
                s.actions(new int[]{xime.R.drawable.xoeris_content_copy, xime.R.drawable.xoeris_tune, xime.R.drawable.xoeris_music, xime.R.drawable.xoeris_fade}, new String[]{"Split", "Adjust", "Audio", "Effects"});
                break;
            case 1:
                s.video(0, "00:04 / 00:12");
                s.timeline();
                break;
            case 2:
                s.top(xime.R.drawable.xoeris_fade, "Effects", 0);
                s.photos(3, 2, 2, 1);
                s.progress("Intensity", 70);
                break;
            case 3:
                s.top(xime.R.drawable.xoeris_music, "Sound", xime.R.drawable.xoeris_plus);
                s.row(xime.R.drawable.xoeris_music_note, "Calm morning", "Music", "0:32");
                s.row(xime.R.drawable.xoeris_volume_up, "Whoosh", "Effect", "0:01");
                s.timeline();
                break;
            case 4:
                s.notice(xime.R.drawable.xoeris_mic, "HIMAGINE", "Voice-over", "The microphone is used only while recording");
                s.progress("Recording 00:07", 40);
                s.timeline();
                break;
            case 5:
                s.video(1, "Export  •  1080p 60 fps");
                s.progress("Exporting", 90);
                break;
            default:
                break;
        }
    }
}
