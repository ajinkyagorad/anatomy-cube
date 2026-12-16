package com.triton.anatomycube;

import android.app.Activity;
import android.app.Fragment;
import android.app.FragmentManager;
import android.content.ActivityNotFoundException;
import android.content.Context;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.DocumentsContract;
import android.provider.OpenableColumns;
import android.util.Log;

import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;

/**
 * ADD-ON FROM FILE (0.2.61, AnatomyCubeModulePick.cs): Android's own file picker (Storage Access Framework,
 * ACTION_OPEN_DOCUMENT, any type, openable) for an add-on file the owner downloaded with the headset's browser
 * (it lands in Download, which an app cannot read without a storage permission; none is asked for: the picker
 * grants a read of the one document the user chose, nothing else).
 *
 * A headless framework Fragment added to the Unity activity starts the picker and receives its result, so no
 * activity has to be declared in the manifest and no permission is added. C# polls the static state from the main
 * thread (no UnitySendMessage, no callback object). The copy of the chosen document runs on a Java thread
 * (ContentResolver.openInputStream to a FileOutputStream, 1 MB at a time, fsync at the end); C# picks the target
 * (a ".part" file), checks the free space before and renames, verifies and mounts after.
 */
public class AnatomyCubeFilePicker extends Fragment {
    static final String TAG = "AnatomyCubePicker", FRAG = "AnatomyCubeFilePicker";
    static final int REQUEST = 0x4AC3;
    public static final int IDLE = 0, BUSY = 1, DONE = 2, CANCELLED = 3, FAILED = 4;

    static volatile Context s_Ctx;
    // the picker: state, and what was chosen
    static volatile int s_State = IDLE;
    static volatile String s_Uri = "", s_Name = "", s_Error = "";
    static volatile long s_Size = -1;
    // the copy
    static volatile int s_Copy = IDLE;
    static volatile long s_Copied;
    static volatile String s_CopyError = "";

    public static int state() { return s_State; }
    public static String uri() { return s_Uri; }
    public static String name() { return s_Name; }
    public static long size() { return s_Size; }
    public static String error() { return s_Error; }
    public static int copyState() { return s_Copy; }
    public static long copied() { return s_Copied; }
    public static String copyError() { return s_CopyError; }
    /** C# has read the result: back to idle. */
    public static void reset() { if (s_State != BUSY) s_State = IDLE; if (s_Copy != BUSY) s_Copy = IDLE; }

    /** Opens the system file picker over the activity. False when one is already open. */
    public static boolean pick(final Activity a) {
        if (a == null || s_State == BUSY) return false;
        s_Ctx = a.getApplicationContext();
        s_Uri = ""; s_Name = ""; s_Error = ""; s_Size = -1; s_State = BUSY;
        a.runOnUiThread(new Runnable() {
            public void run() {
                try {
                    FragmentManager fm = a.getFragmentManager();
                    Fragment old = fm.findFragmentByTag(FRAG);
                    if (old != null) fm.beginTransaction().remove(old).commitAllowingStateLoss();
                    fm.beginTransaction().add(new AnatomyCubeFilePicker(), FRAG).commitAllowingStateLoss();
                } catch (Throwable t) {
                    fail("the file picker could not start (" + t + ")");
                }
            }
        });
        return true;
    }

    public AnatomyCubeFilePicker() { }

    static void fail(String why) { Log.w(TAG, why); s_Error = why; s_State = FAILED; }

    @Override
    public void onCreate(Bundle saved) {
        super.onCreate(saved);
        if (saved != null) return;   // re-made with its activity while the picker is open: the result still comes here
        Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        i.addCategory(Intent.CATEGORY_OPENABLE);
        i.setType("*/*");
        try {   // start in Download, where the browser put the file (a hint: the picker may ignore it)
            i.putExtra(DocumentsContract.EXTRA_INITIAL_URI, DocumentsContract.buildRootUri("com.android.providers.downloads.documents", "downloads"));
        } catch (Throwable t) { /* (only a hint) */ }
        try {
            startActivityForResult(i, REQUEST);
        } catch (ActivityNotFoundException e) {
            fail("this headset has no system file picker (ACTION_OPEN_DOCUMENT)");
            close();
        } catch (Throwable t) {
            fail("the file picker could not start (" + t + ")");
            close();
        }
    }

    @Override
    public void onActivityResult(int request, int result, Intent data) {
        if (request != REQUEST) return;
        Uri u = result == Activity.RESULT_OK && data != null ? data.getData() : null;
        if (u == null) { s_State = CANCELLED; close(); return; }
        String name = ""; long size = -1; Cursor c = null;
        try {
            c = s_Ctx.getContentResolver().query(u, new String[] { OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE }, null, null, null);
            if (c != null && c.moveToFirst()) {
                int n = c.getColumnIndex(OpenableColumns.DISPLAY_NAME), s = c.getColumnIndex(OpenableColumns.SIZE);
                if (n >= 0 && !c.isNull(n)) name = c.getString(n);
                if (s >= 0 && !c.isNull(s)) size = c.getLong(s);
            }
        } catch (Throwable t) {
            Log.w(TAG, "name and size of the chosen file not read: " + t);
        } finally {
            if (c != null) c.close();
        }
        if (name == null || name.isEmpty()) name = u.getLastPathSegment();
        s_Uri = u.toString(); s_Name = name != null ? name : ""; s_Size = size; s_State = DONE;
        close();
    }

    void close() {
        try { getFragmentManager().beginTransaction().remove(this).commitAllowingStateLoss(); }
        catch (Throwable t) { Log.w(TAG, "picker fragment not removed: " + t); }
    }

    /** Copies the chosen document to dest on a worker thread; progress in copied(), the end in copyState(). */
    public static boolean copy(final String uri, final String dest) {
        if (s_Ctx == null || s_Copy == BUSY) return false;
        s_Copied = 0; s_CopyError = ""; s_Copy = BUSY;
        Thread t = new Thread(new Runnable() {
            public void run() {
                InputStream in = null; FileOutputStream out = null;
                try {
                    in = s_Ctx.getContentResolver().openInputStream(Uri.parse(uri));
                    if (in == null) throw new IOException("the chosen file could not be opened");
                    out = new FileOutputStream(dest);
                    byte[] b = new byte[1 << 20]; long total = 0;
                    for (int n; (n = in.read(b)) != -1; ) {
                        if (n == 0) continue;
                        out.write(b, 0, n); total += n; s_Copied = total;
                    }
                    out.getFD().sync();
                    out.close(); out = null;
                    s_Copy = DONE;
                } catch (Throwable e) {
                    s_CopyError = e.getClass().getSimpleName() + (e.getMessage() != null ? ": " + e.getMessage() : "");
                    s_Copy = FAILED;
                } finally {
                    try { if (in != null) in.close(); } catch (Throwable e) { }
                    try { if (out != null) out.close(); } catch (Throwable e) { }
                }
            }
        }, "AnatomyCube add-on copy");
        t.setDaemon(true);
        t.start();
        return true;
    }
}
