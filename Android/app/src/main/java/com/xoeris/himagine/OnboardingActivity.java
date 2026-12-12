package com.xoeris.himagine;

import android.app.Activity;
import android.graphics.Typeface;

import java.util.Arrays;
import java.util.List;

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
    protected Class<? extends Activity> home() {
        return HubActivity.class;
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
    protected void draw(Sheet s, int page) {
        switch (page) {
            case 0: {
                s.box(48,120,224,140,10,Sheet.HIGH); s.poly(s.accent,44,84,262,40,270,74,52,118); for(int i=0;i<4;i++)s.poly(Sheet.BLACK,70+i*52,79-i*10.5f,94+i*52,74-i*10.5f,86+i*52,106-i*10.5f,62+i*52,111-i*10.5f); s.poly(s.soft,136,160,200,192,136,224); s.text(62,248,13,Sheet.INK,"scene 1  take 1");
                break;
            }
            case 1: {
                s.box(30,36,260,118,8,0xFF241D36); s.dot(228,70,18,s.accent); s.poly(s.soft,30,154,110,82,176,154); int[] c={s.accent,s.soft,Sheet.HIGH}; for(int i=0;i<3;i++){float y=172+i*32; s.box(30+i*34,y,110,26,4,c[i]); s.box(146+i*34,y,110-i*40,26,4,c[(i+1)%3]);} s.box(158,162,4,108,2,Sheet.WHITE); s.poly(Sheet.WHITE,148,156,172,156,160,172);
                break;
            }
            case 2: {
                for(int i=0;i<6;i++){float x=38+(i%3)*84,y=44+(i/3)*112; s.box(x,y,76,90,6,Sheet.HIGH); s.dot(x+38,y+34,18,i==1?Sheet.WHITE:i==3?s.accent:s.soft); s.poly(i==4?s.accent:0xFF4A3D6B,x+10,y+82,x+38,y+50,x+66,y+82);} s.box(34,152,84,3,1,s.accent); String[] n={"Glow","Glitch","Film","Blur","Zoom","VHS"}; for(int i=0;i<6;i++)s.middle(76+(i%3)*84,148+(i/3)*112,12,Sheet.WHITE,n[i]);
                break;
            }
            case 3: {
                for(int i=0;i<19;i++){float h=14+(i*47)%96; s.box(34+i*13.4f,104-h/2,8,h,4,i<8?s.accent:Sheet.INK);} s.line(142,44,142,166,3,Sheet.WHITE); for(int i=0;i<3;i++){float y=190+i*32; s.box(40,y+4,240,4,2,Sheet.HIGH); s.dot(90+i*70,y+6,11,i==1?s.accent:s.soft);}
                break;
            }
            case 4: {
                s.dot(160,120,96,s.faint); s.box(128,46,64,118,32,s.accent); for(int i=0;i<3;i++)s.box(140,70+i*18,40,5,2,Sheet.BLACK); s.arc(160,128,58,9,0,180,Sheet.WHITE); s.box(155,184,10,34,4,Sheet.WHITE); s.box(122,216,76,10,5,Sheet.WHITE); s.dot(92,258,10,0xFFFF453A); s.text(108,263,14,Sheet.WHITE,"only while recording");
                break;
            }
            case 5: {
                s.box(58,42,204,204,102,Sheet.HIGH); s.arc(160,144,102,14,-90,310,s.accent); s.box(146,92,28,70,6,Sheet.WHITE); s.poly(Sheet.WHITE,118,116,160,70,202,116); s.box(110,180,100,12,6,Sheet.WHITE); s.middle(160,276,16,s.accent,"1080p  60 fps"); s.dot(44,60,7,s.soft); s.dot(280,230,10,s.soft);
                break;
            }
            default:
                break;
        }
    }
}
