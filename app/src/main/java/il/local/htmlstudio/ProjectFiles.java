package il.local.htmlstudio;

import android.content.ContentResolver;
import android.database.Cursor;
import android.net.Uri;
import android.provider.DocumentsContract;
import android.provider.DocumentsContract.Document;
import android.webkit.MimeTypeMap;
import android.webkit.WebResourceResponse;
import java.io.*;
import java.nio.*;
import java.nio.charset.*;
import java.util.*;
import java.util.zip.*;

final class ProjectFiles {
    private static final long MAX_BYTES = 512L * 1024 * 1024;
    private static final int MAX_ITEMS = 16000;
    private int count;
    private long bytes;
    private final byte[] buffer = new byte[32768];

    static File child(File root, String path) throws IOException {
        File resolved = new File(root, path).getCanonicalFile();
        if (!resolved.getPath().startsWith(root.getCanonicalPath() + File.separator))
            throw new IOException("נתיב מחוץ לפרויקט");
        return resolved;
    }

    static boolean html(String name) {
        String lower = name.toLowerCase(Locale.ROOT);
        return lower.endsWith(".html") || lower.endsWith(".htm");
    }

    void copy(InputStream from, File target) throws IOException {
        if (from == null) throw new IOException("הקובץ אינו זמין");
        File parent = target.getParentFile();
        if (!parent.isDirectory() && !parent.mkdirs()) throw new IOException("יצירת התיקייה נכשלה");
        if (!target.createNewFile()) throw new IOException("שם כפול בפרויקט");
        try (OutputStream out = new FileOutputStream(target)) {
            int n;
            while ((n = from.read(buffer)) != -1) {
                bytes += n;
                if (bytes > MAX_BYTES) throw new IOException("גודל הפרויקט עולה על 512 מ״ב");
                out.write(buffer, 0, n);
            }
        }
    }

    private void item() throws IOException {
        if (++count > MAX_ITEMS) throw new IOException("יותר מדי קבצים בפרויקט");
    }

    // Names without the ZIP UTF-8 flag arrive through this charset, which keeps every raw byte
    // in a private-use character so that entryName can tell them from names that were flagged.
    private static final int RAW_BASE = 0xF700;
    private static final Charset RAW = new Charset("x-studio-raw", null) {
        @Override public boolean contains(Charset other) { return false; }
        @Override public CharsetEncoder newEncoder() { throw new UnsupportedOperationException(); }
        @Override public CharsetDecoder newDecoder() {
            return new CharsetDecoder(this, 1, 1) {
                @Override protected CoderResult decodeLoop(ByteBuffer in, CharBuffer out) {
                    while (in.hasRemaining()) {
                        if (!out.hasRemaining()) return CoderResult.OVERFLOW;
                        int b = in.get() & 0xFF;
                        out.put((char)(b < 0x80 ? b : RAW_BASE + b));
                    }
                    return CoderResult.UNDERFLOW;
                }
            };
        }
    };
    static String entryName(String stored) {
        byte[] bytes = new byte[stored.length()];
        int dos = 0, windows = 0;
        boolean raw = false;
        for (int i = 0; i < bytes.length; i++) {
            int c = stored.charAt(i), b = c - RAW_BASE;
            if (b >= 0x80 && b <= 0xFF) raw = true;
            else if (c < 0x80) b = c;
            else return stored.replace('\\', '/');
            if (b >= 0x80 && b <= 0x9A) dos++;
            if (b >= 0xE0 && b <= 0xFA) windows++;
            bytes[i] = (byte)b;
        }
        if (!raw) return stored.replace('\\', '/');
        try {
            return StandardCharsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes)).toString().replace('\\', '/');
        } catch (CharacterCodingException ignored) { }
        // Windows Explorer uses the Hebrew DOS code page. Some older tools use Windows-1255.
        int first = windows > dos ? 0xE0 : 0x80;
        StringBuilder name = new StringBuilder();
        for (byte value : bytes) {
            int b = value & 0xFF;
            name.append(b < 0x80 ? (char)b : b >= first && b <= first + 26 ? (char)(0x05D0 + b - first) : '_');
        }
        return name.toString().replace('\\', '/');
    }

    void zip(InputStream input, File root) throws IOException {
        try (ZipInputStream zip = new ZipInputStream(input, RAW)) {
            ZipEntry entry;
            while ((entry = zip.getNextEntry()) != null) {
                item();
                String name = entryName(entry.getName());
                if (name.startsWith("/") || Arrays.asList(name.split("/")).contains("..") || name.split("/").length > 96)
                    throw new IOException("נתיב ZIP לא תקין");
                if (name.endsWith("/") || name.startsWith("__MACOSX/")) continue;
                copy(zip, child(root, name));
            }
        }
    }

    void tree(ContentResolver resolver, Uri tree, String id, File parent, int depth) throws IOException {
        if (depth > 96) throw new IOException("עומק תיקיות גדול מדי");
        Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(tree, id);
        String[] cols = {Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_MIME_TYPE};
        try (Cursor c = resolver.query(children, cols, null, null, null)) {
            if (c == null) throw new IOException("קריאת התיקייה נכשלה");
            while (c.moveToNext()) {
                item();
                String name = c.getString(1);
                if (name == null || name.contains("/") || name.contains("\\") || name.equals(".") || name.equals(".."))
                    throw new IOException("שם קובץ לא תקין");
                File target = child(parent, name);
                if (Document.MIME_TYPE_DIR.equals(c.getString(2))) {
                    if (!target.mkdir()) throw new IOException("יצירת תיקייה נכשלה");
                    tree(resolver, tree, c.getString(0), target, depth + 1);
                } else {
                    Uri uri = DocumentsContract.buildDocumentUriUsingTree(tree, c.getString(0));
                    try (InputStream in = resolver.openInputStream(uri)) { copy(in, target); }
                }
            }
        }
    }

    static File siteRoot(File f) {
        File[] children;
        while ((children = f.listFiles()) != null && children.length == 1 && children[0].isDirectory()) f = children[0];
        return f;
    }

    static List<String> pages(File root) {
        ArrayList<String> out = new ArrayList<>();
        scan(root, "", out);
        out.sort((a, b) -> {
            int rank = Integer.compare(rank(a), rank(b));
            return rank == 0 ? a.compareToIgnoreCase(b) : rank;
        });
        return out;
    }

    private static int rank(String path) {
        if (path.equalsIgnoreCase("index.html") || path.equalsIgnoreCase("index.htm")) return 0;
        return path.contains("/") ? 2 : 1;
    }

    private static void scan(File dir, String prefix, List<String> out) {
        File[] files = dir.listFiles();
        if (files == null) return;
        for (File f : files) {
            String path = prefix + f.getName();
            if (f.isDirectory()) scan(f, path + "/", out);
            else if (html(path)) out.add(path);
        }
    }

    static WebResourceResponse error(int code, String reason) {
        return new WebResourceResponse("text/plain", "UTF-8", code, reason, Collections.emptyMap(),
            new ByteArrayInputStream(reason.getBytes(java.nio.charset.StandardCharsets.UTF_8)));
    }

    static WebResourceResponse serve(File root, String path, String range, boolean head) throws IOException {
        if (path == null || path.equals("/")) path = "/index.html";
        File f = child(root, path.substring(1));
        if (f.isDirectory()) f = child(f, "index.html");
        if (!f.isFile()) return error(404, "Not Found");
        String name = f.getName().toLowerCase(Locale.ROOT);
        String ext = name.substring(name.lastIndexOf('.') + 1);
        String mime = MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext);
        switch (ext) {
            case "html": case "htm": mime = "text/html"; break;
            case "mjs": case "js": mime = "text/javascript"; break;
            case "css": mime = "text/css"; break;
            case "wasm": mime = "application/wasm"; break;
            case "json": case "map": mime = "application/json"; break;
            case "svg": mime = "image/svg+xml"; break;
        }
        long size = f.length(), start = 0, end = size - 1;
        boolean partial = range != null && range.startsWith("bytes=");
        if (partial) {
            try {
                String[] parts = range.substring(6).split("-", -1);
                if (parts.length != 2) throw new NumberFormatException();
                if (parts[0].isEmpty()) start = Math.max(0, size - Long.parseLong(parts[1]));
                else {
                    start = Long.parseLong(parts[0]);
                    if (!parts[1].isEmpty()) end = Math.min(end, Long.parseLong(parts[1]));
                }
                if (start < 0 || start > end) throw new NumberFormatException();
            } catch (NumberFormatException e) { return error(416, "Range Not Satisfiable"); }
        }
        long length = end - start + 1;
        Map<String,String> headers = new HashMap<>();
        headers.put("Accept-Ranges", "bytes");
        headers.put("Content-Length", Long.toString(length));
        if (partial) headers.put("Content-Range", "bytes " + start + "-" + end + "/" + size);
        InputStream body = null;
        if (!head) {
            // WebView skips to the start of the requested range by itself, so the stream begins
            // at the start of the file and only its end is limited here.
            final long limit = end + 1;
            body = new FilterInputStream(new FileInputStream(f)) {
                long left = limit;
                @Override public int available() { return (int)Math.min(Integer.MAX_VALUE, left); }
                @Override public long skip(long n) throws IOException {
                    long skipped = super.skip(Math.max(0, Math.min(n, left)));
                    left -= skipped;
                    return skipped;
                }
                @Override public boolean markSupported() { return false; }
                @Override public int read(byte[] b, int off, int len) throws IOException {
                    if (left == 0) return -1;
                    int n = super.read(b, off, (int)Math.min(len, left));
                    if (n > 0) left -= n;
                    return n;
                }
                @Override public int read() throws IOException {
                    if (left == 0) return -1;
                    int n = super.read();
                    if (n >= 0) left--;
                    return n;
                }
            };
        }
        return new WebResourceResponse(mime == null ? "application/octet-stream" : mime, null,
            partial ? 206 : 200, partial ? "Partial Content" : "OK", headers, body);
    }

    static String fingerprint(File folder) throws IOException {
        try {
            java.security.MessageDigest digest=java.security.MessageDigest.getInstance("SHA-256");
            hashEntry(folder,digest,new byte[65536]);
            return android.util.Base64.encodeToString(digest.digest(),android.util.Base64.NO_WRAP);
        } catch(java.security.NoSuchAlgorithmException e) {throw new AssertionError(e);}
    }
    private static void hashEntry(File entry,java.security.MessageDigest digest,byte[] buffer) throws IOException {
        if(entry.isDirectory()) {
            digest.update((byte)1);
            File[] children=entry.listFiles();
            if(children==null)throw new IOException("לא ניתן לקרוא את התיקייה");
            java.util.Arrays.sort(children);
            for(File child:children) {
                digest.update(child.getName().getBytes(java.nio.charset.StandardCharsets.UTF_8));
                digest.update((byte)0);
                hashEntry(child,digest,buffer);
            }
            digest.update((byte)0);
        } else {
            digest.update((byte)2);
            digest.update(java.nio.ByteBuffer.allocate(8).putLong(entry.length()).array());
            try(InputStream in=new FileInputStream(entry)) {
                int count;while((count=in.read(buffer))!=-1)digest.update(buffer,0,count);
            }
        }
    }
    static void discardIncomplete(File dir) {
        File[] files = dir.listFiles();
        if (files != null) for (File f : files) discardIncomplete(f);
        dir.delete();
    }
}