package app.framecut;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.net.Uri;
import android.text.format.Formatter;
import java.io.*;
import java.util.Arrays;
import java.util.Comparator;
import java.util.HashSet;

/** Only completed recordings appear here. Keep a private copy until the destination closes successfully. */
final class PendingRecordings {
    private static final HashSet<String> busy = new HashSet<>();
    private static File directory(Context c) { return new File(c.getFilesDir(), "pending-recordings"); }

    static File create(Context c) throws IOException {
        File dir = directory(c);
        if (!dir.isDirectory() && !dir.mkdirs()) throw new IOException(L.pick("无法创建录制目录","Cannot create recording folder"));
        return File.createTempFile("FrameCut_"+System.currentTimeMillis()+"_", ".partial", dir);
    }

    static final class Result {
        final Uri uri;
        final String message;
        Result(Uri uri, String message) { this.uri = uri; this.message = message; }
    }

    static Result complete(Context c, File partial, String ext) {
        File ready = new File(directory(c), partial.getName().replace(".partial", "."+ext));
        synchronized (busy) {
            if (!partial.renameTo(ready)) {
                // The media is complete. Preserve it even when metadata writes fail on a full volume.
                return new Result(null, L.pick("空间不足，成片已保留。请腾出空间后重试。","Recording retained. Free space and retry."));
            }
            busy.add(ready.getName());
        }
        return write(c, ready, false);
    }

    private static Result write(Context c, File ready, boolean album) {
        try {
            String name = ready.getName();
            String ext = name.substring(name.lastIndexOf('.')+1);
            Result saved = MobileRecording.publish(c, ready, ext, album);
            if (!ready.delete()) {
                ready.renameTo(new File(ready.getParentFile(), name+".saved"));
            }
            return saved;
        } catch (IOException | RuntimeException | OutOfMemoryError error) {
            return new Result(null, L.pick("成片保留在应用内。请到首页「待保存」重试或另存到相册。",
                    "Recording kept in the app. Open Pending on the home page to retry or save to the gallery."));
        } finally {
            synchronized (busy) { busy.remove(ready.getName()); }
            Shots.announce(c);
        }
    }

    static File[] list(Context c) {
        File[] files;
        synchronized (busy) {
            files = directory(c).listFiles((dir, name) -> !busy.contains(name)
                    && name.startsWith("FrameCut_") && (name.endsWith(".mp4") || name.endsWith(".mkv") || name.endsWith(".gif")));
        }
        if (files == null) return new File[0];
        Arrays.sort(files, Comparator.comparing(File::getName).reversed());
        return files;
    }

    static void show(Activity a) {
        File[] files = list(a);
        if (files.length == 0) { Shots.announce(a); return; }
        String[] labels = new String[files.length];
        for (int i = 0; i < files.length; i++) {
            File f = files[i];
            String name = f.getName();
            labels[i] = android.text.format.DateFormat.format("yyyy-MM-dd HH:mm:ss", f.lastModified())
                    + "  " + name.substring(name.lastIndexOf('.')+1).toUpperCase(java.util.Locale.ROOT)
                    + "  " + Formatter.formatFileSize(a, f.length());
        }
        new AlertDialog.Builder(a).setTitle(L.pick("待保存的录制","Pending recordings"))
                .setItems(labels, (dialog, n) -> new AlertDialog.Builder(a).setTitle(labels[n])
                    .setItems(new String[]{L.pick("重试当前目录","Retry current folder"), L.pick("另存到系统相册","Save to gallery"),
                            L.pick("放弃这份录制","Discard recording")}, (d, action) -> {
                        if (action < 2) retry(a, files[n], action == 1);
                        else new AlertDialog.Builder(a).setTitle(L.pick("删除这份未保存的录制？","Delete this unsaved recording?"))
                            .setMessage(L.pick("删除后无法恢复。","This cannot be undone."))
                            .setNegativeButton(android.R.string.cancel, null)
                            .setPositiveButton(L.pick("确认删除","Delete"), (x,y) -> {
                                synchronized (busy) {
                                    if (!busy.contains(files[n].getName()) && !files[n].delete())
                                        Library.toast(a,L.pick("未能删除","Could not delete"));
                                }
                                Shots.announce(a);
                            }).show();
                    }).show()).show();
    }

    private static void retry(Activity a, File f, boolean album) {
        synchronized (busy) {
            if (!f.isFile() || !busy.add(f.getName())) return;
        }
        Context c = a.getApplicationContext();
        Shots.announce(c);
        Library.toast(a,L.pick("正在保存…","Saving…"));
        new Thread(() -> {
            Result result = write(c, f, album);
            a.runOnUiThread(() -> Library.toast(c, result.message));
        }, "framecut-retry").start();
    }
}
