package app.framecut;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.*;
import android.net.Uri;
import android.provider.DocumentsContract;
import android.text.format.Formatter;
import java.io.File;
import java.util.*;
import java.util.regex.Pattern;

/** Reclaim only our own import copies, never the original selected by the user. */
final class LibraryStorage {
    static final String[] DESTINATIONS = {"photoTree","videoTree","gifTree"};
    private static final Pattern IMPORT = Pattern.compile("(?:[a-f0-9-]{36}|[a-f0-9]{64})\\.[a-zA-Z0-9]{1,10}");

    static void destination(Context c, String key, Uri folder) {
        SharedPreferences p = Library.prefs(c);
        String old = p.getString(key, "");
        String next = folder == null ? "" : folder.toString();
        if (old.equals(next)) return;
        if (folder == null) p.edit().remove(key).apply();
        else p.edit().putString(key, next).apply();
        if (!old.isEmpty()) releaseLater(c, Uri.parse(old));
    }

    private static boolean uses(Uri grant, Uri item) {
        if (grant.equals(item)) return true;
        if (!Objects.equals(grant.getAuthority(),item.getAuthority()) || !DocumentsContract.isTreeUri(grant)
                || grant.getPathSegments().size()!=2 || !DocumentsContract.isTreeUri(item)) return false;
        return DocumentsContract.getTreeDocumentId(grant).equals(DocumentsContract.getTreeDocumentId(item));
    }

    // Recheck references after queued edits. A favorite may still need read access
    // to a child of a former output tree, but it never needs the write grant.
    static void releaseLater(Context context, Uri removed) {
        Context c = context.getApplicationContext();
        Shots.IO.execute(() -> {
            try {
                List<Library.Item> favorites = Library.list(c);
                for (UriPermission permission : c.getContentResolver().getPersistedUriPermissions()) {
                    Uri grant = permission.getUri();
                    if (!uses(grant, removed)) continue;
                    boolean output = false, referenced = false;
                    for (String name : DESTINATIONS) {
                        String target = Library.prefs(c).getString(name, "");
                        if (!target.isEmpty() && uses(grant, Uri.parse(target))) output = true;
                    }
                    if (output) continue;
                    for (Library.Item item : favorites)
                        if (!item.text() && uses(grant, item.uri())) { referenced = true; break; }
                    int flags = permission.isWritePermission() ? Intent.FLAG_GRANT_WRITE_URI_PERMISSION : 0;
                    if (!referenced && permission.isReadPermission()) flags |= Intent.FLAG_GRANT_READ_URI_PERMISSION;
                    if (flags != 0) c.getContentResolver().releasePersistableUriPermission(grant, flags);
                }
            } catch (RuntimeException ignored) { /* Keep data accessible if the index cannot be read. */ }
        });
    }

    static boolean imported(Context c, Library.Item item) {
        if (item.text()) return false;
        Uri u = item.uri();
        List<String> parts = u.getPathSegments();
        return "content".equals(u.getScheme()) && (c.getPackageName()+".images").equals(u.getAuthority())
                && parts.size()==2 && parts.get(0).equals("imports") && IMPORT.matcher(parts.get(1)).matches();
    }

    private static HashSet<String> referenced(Context c) {
        HashSet<String> keep = new HashSet<>();
        for (Library.Item i : Library.list(c)) if (imported(c,i)) keep.add(i.uri().getLastPathSegment());
        return keep;
    }

    // Recheck after confirmation. Neither new copies nor files re-added in the meantime are candidates.
    static int removeUnreferenced(Context c, List<File> candidates) {
        synchronized (Library.class) {
            File dir = new File(c.getFilesDir(), "imports");
            HashSet<String> keep = referenced(c);
            int removed = 0;
            for (File f : candidates) {
                if (!dir.equals(f.getParentFile()) || !IMPORT.matcher(f.getName()).matches() ||
                        keep.contains(f.getName()) || !f.isFile()) continue;
                if (f.delete()) removed++;
            }
            return removed;
        }
    }

    static void cleanup(Activity a) {
        Shots.IO.execute(() -> {
            try {
                HashSet<String> keep = referenced(a);
                File[] candidates = new File(a.getFilesDir(), "imports").listFiles(f ->
                        IMPORT.matcher(f.getName()).matches() && !keep.contains(f.getName()) && f.isFile());
                long bytes = 0;
                if (candidates != null) for (File f : candidates) bytes += f.length();
                String size = Formatter.formatFileSize(a, bytes);
                a.runOnUiThread(() -> {
                    if (a.isFinishing() || a.isDestroyed()) return;
                    if (candidates == null || candidates.length == 0) {
                        Library.toast(a,L.pick("没有未收藏的导入副本","No unused import copies"));
                        return;
                    }
                    new AlertDialog.Builder(a).setTitle(L.pick("清理未收藏的副本","Clean up unused copies"))
                        .setMessage(candidates.length+L.pick(" 份，共 "," files, ")+size+"\n"+
                            L.pick("仅删除应用内已无收藏引用的导入副本。请先确认已保存需要的内容，清理后无法恢复。原文件、历史截图和待保存录制都会保留。",
                                   "Deletes only local imports no longer in Favorites. Save anything you still need first. This cannot be undone. Originals, history and pending recordings are kept."))
                        .setNegativeButton(android.R.string.cancel, null)
                        .setPositiveButton(L.pick("清理","Clean up"), (d,n) -> Shots.IO.execute(() -> {
                            try {
                                int removed = removeUnreferenced(a, Arrays.asList(candidates));
                                a.runOnUiThread(() -> Library.toast(a,L.pick("已清理副本数：","Copies removed: ")+removed));
                            } catch (RuntimeException e) { failed(a); }
                        })).show();
                });
            } catch (RuntimeException e) { failed(a); }
        });
    }

    private static void failed(Activity a) {
        a.runOnUiThread(() -> Library.toast(a,L.pick("无法核对收藏，已停止清理","Could not check favorites. Cleanup stopped.")));
    }
}
