package app.framecut;

import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.net.Uri;
import android.os.Environment;
import android.provider.MediaStore;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.List;
import java.util.Locale;
import java.util.UUID;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.regex.Pattern;

final class Shots {
    static final String CHANGED = "app.framecut.CHANGED";
    static final int DEFAULT_LIMIT = 100;
    static final int MAX_LIMIT = 1000;
    static final String MIME = "image/png";
    static final ExecutorService IO = Executors.newSingleThreadExecutor();
    static final ExecutorService IMAGE_READS = Executors.newFixedThreadPool(2);
    private static final Pattern NAME = Pattern.compile("[0-9]{13}-[0-9a-f-]{36}\\.png");

    private Shots() {}

    static void announce(Context context) {
        context.sendBroadcast(new Intent(CHANGED).setPackage(context.getPackageName()));
    }

    static int limit(Context context) {
        return context.getSharedPreferences("settings", Context.MODE_PRIVATE)
                .getInt("history_limit", DEFAULT_LIMIT);
    }

    static void setLimit(Context context, int limit) {
        context.getSharedPreferences("settings", Context.MODE_PRIVATE)
                .edit().putInt("history_limit", limit).apply();
        trim(context);
    }

    static File directory(Context context) {
        return new File(context.getFilesDir(), "shots");
    }

    static boolean isShotName(String name) {
        return NAME.matcher(name).matches();
    }

    static File[] list(Context context) {
        File[] files = directory(context).listFiles(file -> file.isFile() && isShotName(file.getName()));
        if (files == null) return new File[0];
        Arrays.sort(files, Comparator.comparing(File::getName).reversed());
        return files;
    }

    static long time(File file) {
        return Long.parseLong(file.getName().substring(0, 13));
    }

    static File save(Context context, Bitmap bitmap) throws IOException {
        File directory = directory(context);
        if (!directory.mkdirs() && !directory.isDirectory()) throw new IOException("Screenshot directory");
        // Clean up interrupted writes. All changes to the history run on the same executor.
        File[] partials = directory.listFiles((dir, name) -> name.endsWith(".tmp"));
        if (partials != null) {
            for (File partial : partials) partial.delete();
        }
        String name = String.format(Locale.ROOT, "%013d-%s.png", System.currentTimeMillis(), UUID.randomUUID());
        File file = new File(directory, name);
        File partial = new File(directory, name + ".tmp");
        try {
            try (FileOutputStream output = new FileOutputStream(partial)) {
                if (!bitmap.compress(Bitmap.CompressFormat.PNG, 100, output)) {
                    throw new IOException("Cannot encode screenshot");
                }
            }
            if (!partial.renameTo(file)) throw new IOException("Cannot commit screenshot");
        } finally {
            partial.delete();
        }
        trim(context);
        return file;
    }

    private static void trim(Context context) {
        File[] files = list(context);
        for (int i = limit(context); i < files.length; i++) delete(context, files[i]);
    }

    static boolean delete(Context context, File file) {
        if (!file.delete()) return false;
        context.revokeUriPermission(uri(context, file), Intent.FLAG_GRANT_READ_URI_PERMISSION);
        return true;
    }

    static void exportToAlbum(Context context, File file) throws IOException {
        ContentResolver resolver = context.getContentResolver();
        ContentValues values = new ContentValues();
        values.put(MediaStore.Images.Media.DISPLAY_NAME, displayName(file));
        values.put(MediaStore.Images.Media.MIME_TYPE, MIME);
        values.put(MediaStore.Images.Media.RELATIVE_PATH, Environment.DIRECTORY_PICTURES + "/FrameCut");
        values.put(MediaStore.Images.Media.IS_PENDING, 1);
        Uri uri = resolver.insert(MediaStore.Images.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY), values);
        if (uri == null) throw new IOException("Cannot create album item");
        boolean published = false;
        try {
            try (OutputStream stream = resolver.openOutputStream(uri)) {
                if (stream == null) throw new IOException("Cannot open album item");
                Files.copy(file.toPath(), stream);
            }
            values.clear();
            values.put(MediaStore.Images.Media.IS_PENDING, 0);
            if (resolver.update(uri, values, null, null) != 1) throw new IOException("Cannot publish album item");
            published = true;
        } finally {
            if (!published) resolver.delete(uri, null, null);
        }
    }

    static Uri uri(Context context, File file) {
        return new Uri.Builder().scheme("content").authority(context.getPackageName() + ".images")
                .appendPath("images").appendPath(file.getName()).build();
    }

    static String displayName(File file) {
        return "FrameCut_" + file.getName().substring(0, 22) + ".png";
    }

    static void copy(Context context, File file) {
        ClipboardManager clipboard = context.getSystemService(ClipboardManager.class);
        clipboard.setPrimaryClip(ClipData.newUri(context.getContentResolver(), displayName(file), uri(context, file)));
    }

    static Bitmap decode(File file, int width, int height) {
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inJustDecodeBounds = true;
        BitmapFactory.decodeFile(file.getAbsolutePath(), options);
        options.inJustDecodeBounds = false;
        options.inSampleSize = 1;
        while (options.outWidth / options.inSampleSize > width * 2
                || options.outHeight / options.inSampleSize > height * 2) {
            options.inSampleSize *= 2;
        }
        return BitmapFactory.decodeFile(file.getAbsolutePath(), options);
    }

    static Intent share(Context context, List<File> files) {
        File first = files.get(0);
        Uri firstUri = uri(context, first);
        ClipData clip = ClipData.newUri(context.getContentResolver(), displayName(first), firstUri);
        Intent send = new Intent(files.size() == 1 ? Intent.ACTION_SEND : Intent.ACTION_SEND_MULTIPLE).setType(MIME);
        if (files.size() == 1) {
            send.putExtra(Intent.EXTRA_STREAM, firstUri);
        } else {
            ArrayList<Uri> uris = new ArrayList<>(files.size());
            uris.add(firstUri);
            for (int i = 1; i < files.size(); i++) {
                Uri item = uri(context, files.get(i));
                uris.add(item);
                clip.addItem(new ClipData.Item(item));
            }
            send.putParcelableArrayListExtra(Intent.EXTRA_STREAM, uris);
        }
        send.setClipData(clip);
        send.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        return Intent.createChooser(send, "分享截图");
    }
}
