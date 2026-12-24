using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace HtmlStudio {
    // Called only for entries without the ZIP UTF-8 flag. Explorer writes those in the Hebrew
    // DOS code page, while some other tools write unflagged UTF-8 or Windows-1255.
    internal sealed class ZipNames : Encoding {
        static string Decode(byte[] bytes, int index, int count) {
            try { return new UTF8Encoding(false, true).GetString(bytes, index, count); }
            catch (DecoderFallbackException) { }
            var name = bytes.Skip(index).Take(count);
            int dos = name.Count(b => b >= 0x80 && b <= 0x9A), windows = name.Count(b => b >= 0xE0 && b <= 0xFA);
            return Encoding.GetEncoding(windows > dos ? 1255 : 862).GetString(bytes, index, count);
        }
        public override string GetString(byte[] bytes) { return Decode(bytes, 0, bytes.Length); }
        public override string GetString(byte[] bytes, int index, int count) { return Decode(bytes, index, count); }
        public override int GetCharCount(byte[] bytes, int index, int count) { return Decode(bytes, index, count).Length; }
        public override int GetChars(byte[] bytes, int index, int count, char[] chars, int charIndex) {
            string text = Decode(bytes, index, count);
            text.CopyTo(0, chars, charIndex, text.Length);
            return text.Length;
        }
        public override int GetMaxCharCount(int count) { return count; }
        public override int GetByteCount(char[] chars, int index, int count) { return UTF8.GetByteCount(chars, index, count); }
        public override int GetBytes(char[] chars, int index, int count, byte[] bytes, int byteIndex) {
            return UTF8.GetBytes(chars, index, count, bytes, byteIndex);
        }
        public override int GetMaxByteCount(int count) { return UTF8.GetMaxByteCount(count); }
    }
    internal sealed class LocalProject : IDisposable {
        public string Input, Root, Page, Host;
        private string extracted;

        public static bool IsHtml(string name) {
            string ext = Path.GetExtension(name);
            return String.Equals(ext, ".html", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(ext, ".htm", StringComparison.OrdinalIgnoreCase);
        }
        public static LocalProject Open(string input, string data) {
            var p = new LocalProject();
            try {
                input = Path.GetFullPath(input);
                p.Input = input;
                if (Directory.Exists(input)) p.Root = input;
                else if (!File.Exists(input)) throw new IOException("הקובץ או התיקייה אינם זמינים.");
                else if (IsHtml(input)) { p.Root = Path.GetDirectoryName(input); p.Page = Path.GetFileName(input); }
                else if (Path.GetExtension(input).Equals(".zip", StringComparison.OrdinalIgnoreCase)) {
                    p.extracted = Path.Combine(data, "archives", Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(p.extracted);
                    Extract(input, p.extracted);
                    p.Root = p.extracted;
                    while (true) {
                        var items = Directory.GetFileSystemEntries(p.Root);
                        if (items.Length != 1 || !Directory.Exists(items[0])) break;
                        p.Root = items[0];
                    }
                } else throw new IOException("בחרו תיקייה, קובץ HTML או קובץ ZIP.");
                if (p.Page == null) {
                    var first = p.Pages().FirstOrDefault();
                    if (first == null) throw new IOException("לא נמצאו דפי HTML בפרויקט.");
                    p.Page = first;
                }
                using (var hash = SHA256.Create())
                    p.Host = "p-" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(
                        Program.Remember(input).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant()))).Replace("-", "").Substring(0,32).ToLowerInvariant() + ".studio.invalid";
                return p;
            } catch { p.Dispose(); throw; }
        }
        public IEnumerable<string> Pages() {
            var dirs = new Queue<string>();
            dirs.Enqueue(Root);
            while (dirs.Count > 0) {
                string dir = dirs.Dequeue();
                string[] files, children;
                try { files = Directory.GetFiles(dir); children = Directory.GetDirectories(dir); }
                catch (UnauthorizedAccessException) { continue; }
                foreach (var file in files.Where(IsHtml).OrderBy(f => IsIndex(f) ? 0 : 1).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
                    yield return file.Substring(Root.TrimEnd('\\').Length + 1);
                foreach (var sub in children.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0) dirs.Enqueue(sub);
            }
        }
        private static bool IsIndex(string path) {
            return Path.GetFileNameWithoutExtension(path).Equals("index", StringComparison.OrdinalIgnoreCase);
        }
        public string Url(string page) {
            return "https://" + Host + "/" + String.Join("/", page.Split('\\','/').Select(Uri.EscapeDataString));
        }
        private static void Extract(string input, string root) {
            const long limit = 512L * 1024 * 1024;
            using (var zip = ZipFile.Open(input, ZipArchiveMode.Read, new ZipNames())) {
                if (zip.Entries.Count > 16000) throw new IOException("הארכיון מכיל יותר מדי פריטים.");
                long total = 0;
                byte[] buffer = new byte[65536];
                foreach (var entry in zip.Entries) {
                    string name = entry.FullName.Replace('\\','/');
                    if (name.StartsWith("__MACOSX/", StringComparison.Ordinal)) continue;
                    string[] parts = name.TrimEnd('/').Split('/');
                    if (parts.Length > 96 || parts.Any(part => part.Length == 0 || part.EndsWith(".") ||
                        part.EndsWith(" ") || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                        Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(\.|$)", RegexOptions.IgnoreCase)))
                        throw new InvalidDataException("בארכיון נמצא נתיב לא תקין.");
                    if (name.EndsWith("/")) continue;
                    if (entry.Length > limit-total) throw new InvalidDataException("גודל הפרויקט עולה על 512 מ״ב.");
                    string dest = Path.GetFullPath(Path.Combine(root, String.Join("\\", parts)));
                    if (!dest.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using (var source = entry.Open())
                    using (var target = new FileStream(dest, FileMode.CreateNew, FileAccess.Write)) {
                        int n;
                        while ((n = source.Read(buffer, 0, buffer.Length)) > 0) {
                            total += n;
                            if (total > limit) throw new InvalidDataException("גודל הפרויקט עולה על 512 מ״ב.");
                            target.Write(buffer, 0, n);
                        }
                    }
                }
            }
        }
        public void Dispose() {
            if (extracted != null && Directory.Exists(extracted)) {
                try { Directory.Delete(extracted, true); } catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
        }
    }
}