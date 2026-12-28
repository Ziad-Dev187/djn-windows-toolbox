using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DjnToolbox.Services;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Writers;

namespace DjnToolbox;

/// <summary>
/// Files/media compensation batch: PDF split/metadata, images to PDF,
/// EXIF view/strip, watermark, palette, similar images, empty files,
/// broken shortcuts, folder compare, split/join with manifest, archive
/// listing, TAR.GZ creation, text encoding conversion, CSV/JSON.
/// Outputs always go to new unique files; deletion needs selection plus
/// confirmation and is re-checked right before deleting; reparse points
/// are never followed for deletion or writing.
/// </summary>
public partial class MainWindow
{
    private List<ToolItem> CompensationFileTools() => new()
    {
        Tool("✂️ تقسيم PDF لصفحات أو نطاقات", "✂️ Split PDF into pages or ranges",
            "كل صفحة ملف، أو نطاقات زي 1-3,5,8-10 في ملفات جديدة",
            "Each page as a file, or ranges like 1-3,5,8-10 into new files",
            async () =>
            {
                string? file = PickFile("اختار ملف PDF", "Pick a PDF file", "PDF files|*.pdf");
                if (file == null) return null;
                CfCheckSize(file, 500L * 1024 * 1024);
                Log(L.Working);
                int pageCount = await Task.Run(() =>
                {
                    using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
                    return doc.PageCount;
                });
                if (pageCount == 0)
                    return L.T("الملف مفيهوش صفحات.", "The file has no pages.");
                int mode = PickOneFromList(
                    $"الملف فيه {pageCount} صفحة. طريقة التقسيم:",
                    $"The file has {pageCount} pages. Split mode:",
                    new[]
                    {
                        L.T("كل صفحة في ملف لوحدها", "Each page in its own file"),
                        L.T("نطاقات — كل نطاق في ملف", "Ranges — each range in a file"),
                        L.T("استخراج نطاق واحد بس", "Extract a single range only")
                    });
                if (mode < 0) return null;
                List<(int Start, int End)> ranges;
                if (mode == 0)
                {
                    if (pageCount > 1000)
                        return L.T($"الصفحات {pageCount} أكتر من حد 1000 ملف. استخدم النطاقات.",
                                   $"{pageCount} pages exceed the 1000-file limit. Use ranges.");
                    ranges = Enumerable.Range(1, pageCount).Select(p => (p, p)).ToList();
                }
                else
                {
                    string? text = AskText(
                        $"اكتب النطاقات (مثال: 1-3,5,8-10) — الصفحات من 1 لـ{pageCount}:",
                        $"Type ranges (example: 1-3,5,8-10) — pages 1 to {pageCount}:");
                    if (string.IsNullOrWhiteSpace(text)) return null;
                    ranges = CfParsePageRanges(text, pageCount);
                    if (mode == 2 && ranges.Count != 1)
                        return L.T("اكتب نطاق واحد بس، زي 4-9.", "Type a single range only, like 4-9.");
                }
                string? dest = PickFolder("مكان حفظ الملفات الناتجة", "Where to save the output files");
                if (dest == null) return null;
                if (!Confirm($"هيتعمل {ranges.Count} ملف PDF جديد في:\n{dest}\nالملف الأصلي مش هيتلمس. نكمل؟",
                             $"Create {ranges.Count} new PDF files in:\n{dest}\nThe original stays untouched. Continue?"))
                    return L.Cancelled;
                Log(L.Working);
                var outputs = await Task.Run(() => CfSplitPdf(file, dest, ranges));
                return L.T($"✅ اتعمل {outputs.Count} ملف:\n", $"✅ Created {outputs.Count} files:\n")
                    + Lines(outputs.Take(100).Select(o => "  " + o))
                    + (outputs.Count > 100
                        ? "\n" + L.T($"…و{outputs.Count - 100} ملف كمان في نفس المجلد.",
                                     $"…and {outputs.Count - 100} more in the same folder.")
                        : "");
            }),

        Tool("🖼️ صور إلى PDF", "🖼️ Images to PDF",
            "حوّل مجموعة صور لملف PDF واحد، صفحة لكل صورة",
            "Turn a set of images into one PDF, one page per image",
            async () =>
            {
                string[] files = PickFiles("اختار الصور بالترتيب", "Pick images in order",
                    "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif");
                if (files.Length == 0) return null;
                if (files.Length > 200)
                    return L.T("الحد الأقصى 200 صورة في المرة.", "Maximum 200 images at a time.");
                foreach (string f in files) CfCheckSize(f, 50L * 1024 * 1024);
                int mode = PickOneFromList("مقاس الصفحة:", "Page size:", new[]
                {
                    L.T("A4 بهوامش (اتجاه تلقائي لكل صورة)", "A4 with margins (auto orientation per image)"),
                    L.T("مقاس الصورة نفسه", "The image size itself")
                });
                if (mode < 0) return null;
                string? dest = PickFolder("مكان حفظ ملف PDF", "Where to save the PDF");
                if (dest == null) return null;
                if (!Confirm($"هيتعمل PDF من {files.Length} صورة في:\n{dest}\nنكمل؟",
                             $"Create a PDF from {files.Length} images in:\n{dest}\nContinue?"))
                    return L.Cancelled;
                Log(L.Working);
                string output = await Task.Run(() => CfImagesToPdf(files, dest, mode == 0));
                return L.T($"✅ اتعمل PDF ({files.Length} صفحة):\n{output}",
                           $"✅ PDF created ({files.Length} pages):\n{output}");
            }),

        Tool("🏷️ بيانات PDF الوصفية", "🏷️ PDF metadata",
            "عرض العنوان والمؤلف وغيره وتعديلهم في نسخة جديدة",
            "View title, author and more, and edit them into a new copy",
            async () =>
            {
                string? file = PickFile("اختار ملف PDF", "Pick a PDF file", "PDF files|*.pdf");
                if (file == null) return null;
                CfCheckSize(file, 500L * 1024 * 1024);
                Log(L.Working);
                var info = await Task.Run(() =>
                {
                    using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
                    return (Pages: doc.PageCount, doc.Info.Title, doc.Info.Author,
                        doc.Info.Subject, doc.Info.Keywords, doc.Info.Creator,
                        doc.Info.Producer, doc.Info.CreationDate, doc.Info.ModificationDate);
                });
                string Show(string? v) => string.IsNullOrWhiteSpace(v) ? "—" : v;
                SetOutput(Lines(new[]
                {
                    $"{L.T("الملف", "File")}: {file}",
                    $"{L.T("الحجم", "Size")}: {SystemInfo.FormatBytes(new FileInfo(file).Length)}",
                    $"{L.T("الصفحات", "Pages")}: {info.Pages}",
                    $"{L.T("العنوان", "Title")}: {Show(info.Title)}",
                    $"{L.T("المؤلف", "Author")}: {Show(info.Author)}",
                    $"{L.T("الموضوع", "Subject")}: {Show(info.Subject)}",
                    $"{L.T("الكلمات المفتاحية", "Keywords")}: {Show(info.Keywords)}",
                    $"{L.T("المنشئ", "Creator")}: {Show(info.Creator)}",
                    $"{L.T("المنتج", "Producer")}: {Show(info.Producer)}",
                    $"{L.T("تاريخ الإنشاء", "Created")}: {info.CreationDate:yyyy-MM-dd HH:mm}",
                    $"{L.T("آخر تعديل", "Modified")}: {info.ModificationDate:yyyy-MM-dd HH:mm}"
                }));
                if (!Confirm("تعديل البيانات دي؟ الحفظ هيكون في نسخة جديدة والأصل مش هيتلمس.",
                             "Edit this metadata? Saving goes to a new copy; the original stays untouched."))
                    return null;
                string? title = AskText("العنوان:", "Title:", info.Title ?? "");
                if (title == null) return L.Cancelled;
                string? author = AskText("المؤلف:", "Author:", info.Author ?? "");
                if (author == null) return L.Cancelled;
                string? subject = AskText("الموضوع:", "Subject:", info.Subject ?? "");
                if (subject == null) return L.Cancelled;
                string? keywords = AskText("الكلمات المفتاحية:", "Keywords:", info.Keywords ?? "");
                if (keywords == null) return L.Cancelled;
                string? creator = AskText("المنشئ:", "Creator:", info.Creator ?? "");
                if (creator == null) return L.Cancelled;
                string dest = CfUniquePath(Path.GetDirectoryName(file)!,
                    Path.GetFileNameWithoutExtension(file) + "-metadata.pdf");
                if (!Confirm($"حفظ النسخة المعدّلة في:\n{dest}\nنكمل؟",
                             $"Save the edited copy to:\n{dest}\nContinue?"))
                    return L.Cancelled;
                Log(L.Working);
                await Task.Run(() =>
                {
                    using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Modify);
                    doc.Info.Title = title.Trim();
                    doc.Info.Author = author.Trim();
                    doc.Info.Subject = subject.Trim();
                    doc.Info.Keywords = keywords.Trim();
                    doc.Info.Creator = creator.Trim();
                    doc.Info.ModificationDate = DateTime.Now;
                    doc.Save(dest);
                });
                return L.T($"✅ اتحفظت النسخة المعدّلة:\n{dest}\nملحوظة: بيانات XMP الداخلية (لو موجودة) مش بتتعدل هنا.",
                           $"✅ Edited copy saved:\n{dest}\nNote: internal XMP metadata (if any) is not edited here.");
            }),

        Tool("📷 بيانات EXIF للصورة", "📷 Image EXIF data",
            "الكاميرا والتاريخ والموقع وكل البيانات المخفية في الصورة",
            "Camera, date, location and all hidden data inside the image",
            async () =>
            {
                string? file = PickFile("اختار الصورة", "Pick an image",
                    "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff");
                if (file == null) return null;
                CfCheckSize(file, 100L * 1024 * 1024);
                Log(L.Working);
                return await Task.Run(() => CfExifReport(file));
            }),

        Tool("🧹 إزالة EXIF من نسخ صور", "🧹 Strip EXIF from image copies",
            "نسخ نضيفة من غير موقع وكاميرا وتاريخ — الأصل زي ما هو",
            "Clean copies without location, camera or date — originals untouched",
            async () =>
            {
                string[] files = PickFiles("اختار الصور", "Pick images",
                    "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif");
                if (files.Length == 0) return null;
                if (files.Length > 500)
                    return L.T("الحد الأقصى 500 صورة في المرة.", "Maximum 500 images at a time.");
                if (!Confirm($"هيتعمل نسخ نضيفة من {files.Length} صورة جنب الأصل باسم -clean، مع إعادة ترميز الصورة (JPEG ممكن تتغير جودته حاجة بسيطة) وتثبيت اتجاهها. نكمل؟",
                             $"Create clean copies of {files.Length} images next to the originals with a -clean suffix, re-encoding the image (JPEG quality may change slightly) and fixing orientation. Continue?"))
                    return L.Cancelled;
                Log(L.Working);
                return await Task.Run(() =>
                {
                    int done = 0, removed = 0;
                    var failures = new List<string>();
                    foreach (string file in files)
                    {
                        try
                        {
                            CfCheckSize(file, 100L * 1024 * 1024);
                            using var bitmap = CfLoadOrientedBitmap(file, out int props);
                            string ext = CfOutputExtForImage(Path.GetExtension(file));
                            string dest = CfUniquePath(Path.GetDirectoryName(file)!,
                                Path.GetFileNameWithoutExtension(file) + "-clean" + ext);
                            CfSaveBitmap(bitmap, dest, ext);
                            done++;
                            removed += props;
                        }
                        catch (Exception ex) { failures.Add($"{Path.GetFileName(file)}: {ex.Message}"); }
                    }
                    var lines = new List<string>
                    {
                        L.T($"✅ اتعملت {done} نسخة نضيفة، واتشال {removed} عنصر بيانات وصفية في المجمل.",
                            $"✅ Created {done} clean copies, removing {removed} metadata items in total.")
                    };
                    if (failures.Count > 0)
                    {
                        lines.Add(L.T($"⚠️ فشل {failures.Count}:", $"⚠️ Failed {failures.Count}:"));
                        lines.AddRange(failures.Take(20).Select(f => "  " + f));
                    }
                    return Lines(lines);
                });
            }),

        Tool("💧 علامة مائية على صور", "💧 Watermark images",
            "اسمك أو شعارك على نسخ جديدة من الصور",
            "Your name or brand on new copies of the images",
            async () =>
            {
                string[] files = PickFiles("اختار الصور", "Pick images",
                    "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif");
                if (files.Length == 0) return null;
                if (files.Length > 200)
                    return L.T("الحد الأقصى 200 صورة في المرة.", "Maximum 200 images at a time.");
                string? text = AskText("اكتب العلامة المائية:", "Type the watermark text:");
                if (string.IsNullOrWhiteSpace(text)) return null;
                text = text.Trim();
                if (text.Length > 100)
                    return L.T("العلامة أطول من 100 حرف.", "Watermark is longer than 100 characters.");
                int position = PickOneFromList("مكان العلامة:", "Watermark position:", new[]
                {
                    L.T("تحت يمين", "Bottom right"),
                    L.T("تحت شمال", "Bottom left"),
                    L.T("فوق يمين", "Top right"),
                    L.T("فوق شمال", "Top left"),
                    L.T("في النص مايلة", "Center, diagonal")
                });
                if (position < 0) return null;
                if (!Confirm($"هتتحط العلامة على نسخ جديدة من {files.Length} صورة باسم -watermarked جنب الأصل. نكمل؟",
                             $"Apply the watermark to new copies of {files.Length} images with a -watermarked suffix next to the originals. Continue?"))
                    return L.Cancelled;
                Log(L.Working);
                string mark = text;
                return await Task.Run(() =>
                {
                    int done = 0;
                    var failures = new List<string>();
                    foreach (string file in files)
                    {
                        try
                        {
                            CfCheckSize(file, 100L * 1024 * 1024);
                            using var bitmap = CfLoadOrientedBitmap(file, out _);
                            CfDrawWatermark(bitmap, mark, position);
                            string ext = CfOutputExtForImage(Path.GetExtension(file));
                            string dest = CfUniquePath(Path.GetDirectoryName(file)!,
                                Path.GetFileNameWithoutExtension(file) + "-watermarked" + ext);
                            CfSaveBitmap(bitmap, dest, ext);
                            done++;
                        }
                        catch (Exception ex) { failures.Add($"{Path.GetFileName(file)}: {ex.Message}"); }
                    }
                    var lines = new List<string>
                    {
                        L.T($"✅ اتعملت {done} نسخة بالعلامة المائية.", $"✅ Created {done} watermarked copies.")
                    };
                    if (failures.Count > 0)
                    {
                        lines.Add(L.T($"⚠️ فشل {failures.Count}:", $"⚠️ Failed {failures.Count}:"));
                        lines.AddRange(failures.Take(20).Select(f => "  " + f));
                    }
                    return Lines(lines);
                });
            }),

        Tool("🎨 استخراج لوحة ألوان صورة", "🎨 Extract image color palette",
            "أهم ألوان الصورة بأكواد HEX ونسبها، وملف لوحة جاهز",
            "The image's main colors with HEX codes, shares, and a palette file",
            async () =>
            {
                string? file = PickFile("اختار الصورة", "Pick an image",
                    "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif");
                if (file == null) return null;
                CfCheckSize(file, 100L * 1024 * 1024);
                Log(L.Working);
                return await Task.Run(() => CfPaletteReport(file));
            }),

        Tool("👀 كشف صور متشابهة بصريًا", "👀 Find visually similar images",
            "صور شبه بعض حتى لو مقاسها أو جودتها مختلفة — تقرير بس",
            "Look-alike images even at different sizes or quality — report only",
            async () =>
            {
                string? folder = PickFolder("اختار مجلد الصور", "Pick the images folder");
                if (folder == null) return null;
                int level = PickOneFromList("درجة التشابه:", "Similarity level:", new[]
                {
                    L.T("عادية (موصى بيها)", "Normal (recommended)"),
                    L.T("صارمة — شبه متطابقة بس", "Strict — near-identical only"),
                    L.T("واسعة — تشابه تقريبي", "Loose — approximate similarity")
                });
                if (level < 0) return null;
                int threshold = level == 1 ? 5 : level == 2 ? 15 : 10;
                Log(L.Working);
                return await Task.Run(() => CfSimilarImagesReport(folder, threshold));
            }),

        Tool("🕳️ ملفات فارغة", "🕳️ Empty files",
            "عرض الملفات اللي حجمها صفر وحذف اللي تختاره بتأكيد",
            "List zero-byte files and delete the ones you pick, with confirmation",
            async () =>
            {
                string? folder = PickFolder("اختار المجلد", "Pick a folder");
                if (folder == null) return null;
                CfGuardDeleteFolder(folder);
                Log(L.Working);
                var (candidates, scanned, truncated) = await Task.Run(() =>
                {
                    var found = new List<string>();
                    int count = 0;
                    bool cut = false;
                    foreach (string path in FileTools.SafeEnumerateFiles(folder))
                    {
                        if (++count > 200_000) { cut = true; break; }
                        try
                        {
                            var info = new FileInfo(path);
                            if (info.Length == 0
                                && (info.Attributes & FileAttributes.ReparsePoint) == 0)
                            {
                                found.Add(path);
                                if (found.Count >= 5000) { cut = true; break; }
                            }
                        }
                        catch { /* vanished or denied */ }
                    }
                    found.Sort(StringComparer.OrdinalIgnoreCase);
                    return (found, count, cut);
                });
                if (candidates.Count == 0)
                    return L.T($"مفيش ملفات فارغة 🎉 (اتفحص {scanned} ملف)",
                               $"No empty files 🎉 (scanned {scanned} files)");
                SetOutput(Lines(candidates.Take(300))
                    + (candidates.Count > 300
                        ? "\n" + L.T($"…و{candidates.Count - 300} ملف كمان.", $"…and {candidates.Count - 300} more.")
                        : ""));
                int[] picked = PickManyFromList(
                    $"اتلاقى {candidates.Count} ملف فارغ. اختار اللي يتحذف:",
                    $"Found {candidates.Count} empty files. Pick which to delete:",
                    candidates.Select(p => Path.GetRelativePath(folder, p)).ToList(),
                    Enumerable.Range(0, candidates.Count).ToArray());
                if (picked.Length == 0) return L.Cancelled;
                if (!Confirm($"حذف {picked.Length} ملف فارغ نهائيًا؟ مش هيروحوا سلة المحذوفات.",
                             $"Permanently delete {picked.Length} empty files? They will not go to the Recycle Bin."))
                    return L.Cancelled;
                Log(L.Working);
                var chosen = picked.Select(i => candidates[i]).ToList();
                return await Task.Run(() =>
                {
                    int deleted = 0, skipped = 0, failed = 0;
                    foreach (string path in chosen)
                    {
                        try
                        {
                            // Re-check right before deleting: still empty,
                            // still a plain file inside the chosen folder.
                            if (!CfIsUnderFolder(path, folder) || CfIsReparse(path)
                                || new FileInfo(path).Length != 0)
                            { skipped++; continue; }
                            File.Delete(path);
                            deleted++;
                        }
                        catch { failed++; }
                    }
                    return L.T($"✅ اتحذف {deleted} ملف فارغ. اتخطى {skipped} (اتغيرت حالته) وفشل {failed}.",
                               $"✅ Deleted {deleted} empty files. Skipped {skipped} (changed since scan), failed {failed}.")
                        + (truncated
                            ? "\n" + L.T("⚠️ الفحص وقف عند الحد الأقصى، ممكن يكون فيه ملفات فارغة تانية.",
                                         "⚠️ Scan stopped at the safety limit; more empty files may exist.")
                            : "");
                });
            }),

        Tool("🔗 اختصارات مكسورة", "🔗 Broken shortcuts",
            "اختصارات هدفها اتحذف أو اتنقل — عرض وحذف اللي تختاره بتأكيد",
            "Shortcuts whose target was deleted or moved — list and delete your picks",
            async () =>
            {
                string? folder = PickFolder("اختار المجلد اللي فيه الاختصارات", "Pick the folder with shortcuts");
                if (folder == null) return null;
                CfGuardDeleteFolder(folder);
                Log(L.Working);
                var (broken, okCount, unknownCount, truncated) = await Task.Run(() =>
                {
                    var bad = new List<(string Link, string Target)>();
                    int ok = 0, unknown = 0, scanned = 0;
                    bool cut = false;
                    foreach (string path in FileTools.SafeEnumerateFiles(folder))
                    {
                        if (++scanned > 200_000) { cut = true; break; }
                        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) continue;
                        if (CfIsReparse(path)) { unknown++; continue; }
                        string? target = CfParseLnkTarget(path);
                        if (target == null || target.StartsWith(@"\\", StringComparison.Ordinal))
                        { unknown++; continue; } // unparseable or network: never call it broken
                        if (File.Exists(target) || Directory.Exists(target)) ok++;
                        else bad.Add((path, target));
                        if (bad.Count >= 5000) { cut = true; break; }
                    }
                    bad.Sort((a, b) => string.Compare(a.Link, b.Link, StringComparison.OrdinalIgnoreCase));
                    return (bad, ok, unknown, cut);
                });
                string summary = L.T(
                    $"اختصارات سليمة: {okCount} — مكسورة: {broken.Count} — مقدرناش نتحقق منها (شبكة أو صيغة غير مفهومة): {unknownCount}",
                    $"Healthy shortcuts: {okCount} — broken: {broken.Count} — could not verify (network or unknown format): {unknownCount}");
                if (broken.Count == 0)
                    return summary + "\n" + L.T("مفيش اختصارات مكسورة 🎉", "No broken shortcuts 🎉");
                SetOutput(summary + "\n\n" + Lines(broken.Take(300).Select(b =>
                    $"{Path.GetRelativePath(folder, b.Link)}  →  {b.Target}")));
                int[] picked = PickManyFromList(
                    $"اتلاقى {broken.Count} اختصار مكسور. اختار اللي يتحذف:",
                    $"Found {broken.Count} broken shortcuts. Pick which to delete:",
                    broken.Select(b => $"{Path.GetRelativePath(folder, b.Link)}  →  {b.Target}").ToList(),
                    Enumerable.Range(0, broken.Count).ToArray());
                if (picked.Length == 0) return L.Cancelled;
                if (!Confirm($"حذف {picked.Length} اختصار مكسور نهائيًا؟ الهدف أصلًا مش موجود، والحذف مش هيروح سلة المحذوفات.",
                             $"Permanently delete {picked.Length} broken shortcuts? Their targets are already gone; deletion bypasses the Recycle Bin."))
                    return L.Cancelled;
                Log(L.Working);
                var chosen = picked.Select(i => broken[i].Link).ToList();
                return await Task.Run(() =>
                {
                    int deleted = 0, skipped = 0, failed = 0;
                    foreach (string path in chosen)
                    {
                        try
                        {
                            // Re-parse and re-check right before deleting.
                            string? target = CfParseLnkTarget(path);
                            if (!CfIsUnderFolder(path, folder) || CfIsReparse(path)
                                || target == null || target.StartsWith(@"\\", StringComparison.Ordinal)
                                || File.Exists(target) || Directory.Exists(target))
                            { skipped++; continue; }
                            File.Delete(path);
                            deleted++;
                        }
                        catch { failed++; }
                    }
                    return summary + "\n" + L.T(
                        $"✅ اتحذف {deleted} اختصار مكسور. اتخطى {skipped} (اتغيرت حالته) وفشل {failed}.",
                        $"✅ Deleted {deleted} broken shortcuts. Skipped {skipped} (changed since scan), failed {failed}.")
                        + (truncated
                            ? "\n" + L.T("⚠️ الفحص وقف عند الحد الأقصى، ممكن يكون فيه اختصارات تانية.",
                                         "⚠️ Scan stopped at the safety limit; more shortcuts may exist.")
                            : "");
                });
            }),

        Tool("🪞 مقارنة مجلدين", "🪞 Compare two folders",
            "إيه موجود هنا ومش هناك، وإيه مختلف — بالأسماء والأحجام والبصمات",
            "What is here but not there, and what differs — names, sizes, hashes",
            async () =>
            {
                string? folderA = PickFolder("اختار المجلد الأول", "Pick the first folder");
                if (folderA == null) return null;
                string? folderB = PickFolder("اختار المجلد التاني", "Pick the second folder");
                if (folderB == null) return null;
                if (string.Equals(Path.GetFullPath(folderA).TrimEnd('\\'),
                        Path.GetFullPath(folderB).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return L.T("ده نفس المجلد مرتين.", "That is the same folder twice.");
                Log(L.Working);
                var scan = await Task.Run(() => CfScanFolder(folderA));
                var scanB = await Task.Run(() => CfScanFolder(folderB));
                var sameSize = scan.Files.Keys
                    .Where(k => scanB.Files.TryGetValue(k, out var other)
                        && other.Size == scan.Files[k].Size && scan.Files[k].Size > 0)
                    .ToList();
                bool hash = sameSize.Count > 0 && Confirm(
                    $"فيه {sameSize.Count} ملف بنفس الاسم والحجم في المجلدين. نقارنهم بالبصمة (SHA-256) للتأكد إن المحتوى واحد؟ ده بياخد وقت على حسب الحجم. (لا = أسماء وأحجام بس)",
                    $"{sameSize.Count} files share name and size in both folders. Compare them by SHA-256 hash to confirm identical content? This takes time depending on size. (No = names and sizes only)");
                Log(L.Working);
                return await Task.Run(() => CfCompareReport(folderA, folderB, scan, scanB, hash));
            }),

        Tool("🧩 تقسيم ملف كبير لأجزاء", "🧩 Split a large file into parts",
            "أجزاء بحجم تختاره مع ملف manifest وبصمات للتحقق",
            "Parts of a size you pick, with a manifest and hashes for verification",
            async () =>
            {
                string? file = PickFile("اختار الملف الكبير", "Pick the large file");
                if (file == null) return null;
                if (CfIsReparse(file))
                    return L.T("الملف ده رابط (link) — اختار الملف الأصلي نفسه.",
                               "That file is a link — pick the real file itself.");
                long size = new FileInfo(file).Length;
                if (size == 0) return L.T("الملف فارغ أصلًا.", "The file is already empty.");
                int pick = PickOneFromList(
                    $"حجم الملف {SystemInfo.FormatBytes(size)}. حجم كل جزء:",
                    $"File size {SystemInfo.FormatBytes(size)}. Size of each part:",
                    new[] { "1 MB", "5 MB", "10 MB", "25 MB", "50 MB", "100 MB", "250 MB", "500 MB",
                        L.T("حجم مخصص بالميجا…", "Custom size in MB…") });
                if (pick < 0) return null;
                long partSize;
                if (pick == 8)
                {
                    string? text = AskText("حجم الجزء بالميجابايت (1 لـ100000):",
                        "Part size in megabytes (1 to 100000):");
                    if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long mb)
                        || mb < 1 || mb > 100_000)
                        return L.T("اكتب رقم صحيح من 1 لـ100000.", "Type a whole number from 1 to 100000.");
                    partSize = mb * 1024 * 1024;
                }
                else
                {
                    partSize = new[] { 1L, 5, 10, 25, 50, 100, 250, 500 }[pick] * 1024 * 1024;
                }
                long parts = (size + partSize - 1) / partSize;
                if (parts > 10_000)
                    return L.T($"كده هيطلع {parts} جزء، والحد 10000. كبّر حجم الجزء.",
                               $"That would make {parts} parts; the limit is 10000. Pick a larger part size.");
                string? dest = PickFolder("مكان حفظ الأجزاء", "Where to save the parts");
                if (dest == null) return null;
                if (!Confirm($"هيتقسم الملف لـ{parts} جزء في مجلد جديد جوه:\n{dest}\nمع ملف manifest بالبصمات. الأصل مش هيتلمس. نكمل؟",
                             $"Split the file into {parts} parts in a new folder inside:\n{dest}\nwith a manifest of hashes. The original stays untouched. Continue?"))
                    return L.Cancelled;
                Log(L.Working);
                return await Task.Run(() => CfSplitFile(file, dest, partSize));
            }),

        Tool("🧲 تجميع أجزاء ملف", "🧲 Join file parts",
            "تجميع من الـmanifest مع التحقق من بصمة كل جزء والملف كله",
            "Reassemble from the manifest, verifying every part hash and the whole file",
            async () =>
            {
                string? manifest = PickFile("اختار ملف الـmanifest", "Pick the manifest file",
                    "Manifest JSON|*.manifest.json;*.json");
                if (manifest == null) return null;
                CfCheckSize(manifest, 10L * 1024 * 1024);
                var plan = await Task.Run(() => CfReadManifest(manifest));
                string? dest = PickFolder("مكان حفظ الملف المجمّع", "Where to save the joined file");
                if (dest == null) return null;
                if (!Confirm($"هيتجمع «{plan.OriginalFileName}» ({SystemInfo.FormatBytes(plan.OriginalSize)}) من {plan.Parts.Count} جزء، بعد التحقق من بصمة كل جزء. الحفظ في:\n{dest}\nنكمل؟",
                             $"Join “{plan.OriginalFileName}” ({SystemInfo.FormatBytes(plan.OriginalSize)}) from {plan.Parts.Count} parts, after verifying each part hash. Save to:\n{dest}\nContinue?"))
                    return L.Cancelled;
                Log(L.Working);
                return await Task.Run(() => CfJoinParts(manifest, plan, dest));
            }),

        Tool("🔍 فحص محتويات أرشيف", "🔍 Inspect archive contents",
            "شوف اللي جوه ZIP/RAR/7z/TAR من غير استخراج أي حاجة",
            "See inside ZIP/RAR/7z/TAR without extracting anything",
            async () =>
            {
                string? file = PickFile("اختار الأرشيف", "Pick an archive",
                    "Archives|*.zip;*.rar;*.7z;*.tar;*.gz;*.tgz;*.bz2;*.xz");
                if (file == null) return null;
                Log(L.Working);
                return await Task.Run(() => CfArchiveReport(file));
            }),

        Tool("📦 إنشاء أرشيف TAR.GZ", "📦 Create TAR.GZ archive",
            "ضغط مجلد بصيغة TAR.GZ المشهورة في لينكس والسيرفرات",
            "Compress a folder as TAR.GZ, the Linux/server standard",
            async () =>
            {
                string? folder = PickFolder("اختار المجلد اللي هيتضغط", "Pick the folder to compress");
                if (folder == null) return null;
                Log(L.Working);
                var plan = await Task.Run(() => CfTarPlan(folder));
                if (plan.Files.Count == 0)
                    return L.T("المجلد مفيهوش ملفات تتضغط.", "The folder has no files to compress.");
                string? dest = PickFolder("مكان حفظ الأرشيف", "Where to save the archive");
                if (dest == null) return null;
                if (!Confirm($"هيتضغط {plan.Files.Count} ملف ({SystemInfo.FormatBytes(plan.TotalBytes)}) في أرشيف TAR.GZ جديد جوه:\n{dest}"
                        + (plan.SkippedReparse > 0
                            ? $"\nهيتخطى {plan.SkippedReparse} رابط (link) مش هيتتبع."
                            : "")
                        + "\nنكمل؟",
                             $"Compress {plan.Files.Count} files ({SystemInfo.FormatBytes(plan.TotalBytes)}) into a new TAR.GZ archive inside:\n{dest}"
                        + (plan.SkippedReparse > 0
                            ? $"\n{plan.SkippedReparse} links will be skipped, not followed."
                            : "")
                        + "\nContinue?"))
                    return L.Cancelled;
                Log(L.Working);
                return await Task.Run(() => CfCreateTarGz(folder, dest, plan));
            }),

        Tool("🔤 تحويل ترميز ملف نصي", "🔤 Convert text file encoding",
            "بين UTF-8 وUTF-16 وWindows-1256 العربي — في ملف جديد",
            "Between UTF-8, UTF-16 and Arabic Windows-1256 — into a new file",
            async () =>
            {
                string? file = PickFile("اختار الملف النصي", "Pick the text file",
                    "Text files|*.txt;*.csv;*.md;*.log;*.srt;*.ini;*.json;*.xml|All files|*.*");
                if (file == null) return null;
                CfCheckSize(file, 50L * 1024 * 1024);
                int source = PickOneFromList("ترميز الملف الحالي:", "Current file encoding:", new[]
                {
                    L.T("تلقائي (اكتشاف من الملف)", "Automatic (detect from file)"),
                    "UTF-8", "UTF-16 LE", "UTF-16 BE", "Windows-1256"
                });
                if (source < 0) return null;
                int target = PickOneFromList("الترميز المطلوب:", "Target encoding:", new[]
                {
                    "UTF-8", L.T("UTF-8 مع BOM (لإكسل)", "UTF-8 with BOM (for Excel)"),
                    "UTF-16 LE", "UTF-16 BE", "Windows-1256"
                });
                if (target < 0) return null;
                Log(L.Working);
                var converted = await Task.Run(() => CfConvertEncoding(file, source, target));
                if (converted.Error != null) return converted.Error;
                if (converted.Lossy && !Confirm(
                        "فيه حروف مش موجودة في الترميز المطلوب وهتتبدل بعلامة استفهام. نكمل برضه؟",
                        "Some characters do not exist in the target encoding and will become question marks. Continue anyway?"))
                    return L.Cancelled;
                string tag = new[] { "utf8", "utf8bom", "utf16le", "utf16be", "cp1256" }[target];
                string dest = CfUniquePath(Path.GetDirectoryName(file)!,
                    Path.GetFileNameWithoutExtension(file) + "." + tag + Path.GetExtension(file));
                if (!Confirm($"الحفظ في ملف جديد:\n{dest}\nالأصل مش هيتلمس. نكمل؟",
                             $"Save to a new file:\n{dest}\nThe original stays untouched. Continue?"))
                    return L.Cancelled;
                await Task.Run(() =>
                {
                    using var stream = new FileStream(dest, FileMode.CreateNew,
                        FileAccess.Write, FileShare.None);
                    stream.Write(converted.Bytes!, 0, converted.Bytes!.Length);
                });
                return L.T($"✅ اتحوّل من {converted.SourceUsed} إلى {converted.TargetUsed}:\n{dest}",
                           $"✅ Converted from {converted.SourceUsed} to {converted.TargetUsed}:\n{dest}")
                    + (converted.Lossy
                        ? "\n" + L.T("⚠️ حروف غير مدعومة اتبدلت بعلامة استفهام.",
                                     "⚠️ Unsupported characters were replaced with question marks.")
                        : "");
            }),

        Tool("🔁 تحويل CSV وJSON", "🔁 Convert CSV and JSON",
            "CSV إلى JSON والعكس، مع دعم العربي والفواصل جوه الخلايا",
            "CSV to JSON and back, with Arabic and quoted-cell support",
            async () =>
            {
                string? file = PickFile("اختار ملف CSV أو JSON", "Pick a CSV or JSON file",
                    "CSV / JSON|*.csv;*.json");
                if (file == null) return null;
                CfCheckSize(file, 50L * 1024 * 1024);
                bool toJson;
                if (file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) toJson = true;
                else if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) toJson = false;
                else return L.T("اختار ملف .csv أو .json.", "Pick a .csv or .json file.");
                string dest = CfUniquePath(Path.GetDirectoryName(file)!,
                    Path.GetFileNameWithoutExtension(file) + (toJson ? ".json" : ".csv"));
                if (!Confirm($"هيتحوّل {(toJson ? "CSV إلى JSON" : "JSON إلى CSV")} ويتحفظ في ملف جديد:\n{dest}\nالأصل مش هيتلمس. نكمل؟",
                             $"Convert {(toJson ? "CSV to JSON" : "JSON to CSV")} into a new file:\n{dest}\nThe original stays untouched. Continue?"))
                    return L.Cancelled;
                Log(L.Working);
                return await Task.Run(() => CfConvertCsvJson(file, dest, toJson));
            })
    };

    // ---- Shared helpers for the compensation batch ----

    private sealed record CfPartInfo(string FileName, long Size, string Sha256);

    private sealed record CfManifestPlan(string OriginalFileName, long OriginalSize,
        string OriginalSha256, List<CfPartInfo> Parts);

    private sealed record CfEncodingResult(byte[]? Bytes, string SourceUsed,
        string TargetUsed, bool Lossy, string? Error);

    private sealed record CfTarPlanResult(List<string> Files, long TotalBytes,
        int SkippedReparse, bool Truncated);

    private sealed class CfFolderScan
    {
        public Dictionary<string, (long Size, string Full)> Files { get; } =
            new(StringComparer.OrdinalIgnoreCase);
        public bool Truncated { get; set; }
        public int ReparseFiles { get; set; }
    }

    /// <summary>A path that does not exist yet: name, name-2, name-3, …</summary>
    private static string CfUniquePath(string folder, string fileName)
    {
        string candidate = Path.Combine(folder, fileName);
        if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        // Keep double extensions readable: x.tar.gz -> x-2.tar.gz
        if (fileName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
        {
            stem = fileName[..^7];
            ext = ".tar.gz";
        }
        else if (fileName.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase))
        {
            stem = fileName[..^14];
            ext = ".manifest.json";
        }
        for (int i = 2; i < 10_000; i++)
        {
            candidate = Path.Combine(folder, $"{stem}-{i}{ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
        return Path.Combine(folder,
            $"{stem}-{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..^24] + ext);
    }

    private static bool CfIsReparse(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch { return true; } // unknown: treat as unsafe
    }

    private static void CfCheckSize(string path, long maxBytes)
    {
        long size = new FileInfo(path).Length;
        if (size > maxBytes)
            throw new InvalidOperationException(L.T(
                $"الملف أكبر من الحد الآمن ({SystemInfo.FormatBytes(maxBytes)}): {Path.GetFileName(path)}",
                $"File exceeds the safety limit ({SystemInfo.FormatBytes(maxBytes)}): {Path.GetFileName(path)}"));
    }

    private static bool CfIsUnderFolder(string path, string folder)
    {
        string full = Path.GetFullPath(path);
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Deletion tools may scan user folders (Desktop, Downloads)
    /// but never a drive root or Windows/program folders.</summary>
    private static void CfGuardDeleteFolder(string folder)
    {
        string full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        string? root = Path.GetPathRoot(full);
        bool blocked = root != null && full.Equals(
            root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        foreach (var special in new[]
        {
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData
        })
        {
            string dir = Environment.GetFolderPath(special);
            if (string.IsNullOrEmpty(dir)) continue;
            string prefix = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
            if (full.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(prefix + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                blocked = true;
        }
        if (blocked)
            throw new InvalidOperationException(L.T(
                "ممنوع الحذف من جذر قرص أو مجلدات الويندوز والبرامج. اختار مجلد عادي.",
                "Refusing to delete from a drive root or Windows/program folders. Pick a normal folder."));
    }

    private static string CfTruncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "…";

    // ---- PDF ----

    private static List<(int Start, int End)> CfParsePageRanges(string text, int pageCount)
    {
        var ranges = new List<(int, int)>();
        long totalPages = 0;
        foreach (string raw in text.Split(new[] { ',', '،', ';' },
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string part = raw.Replace(" ", "");
            int dash = part.IndexOf('-', 1);
            int start, end;
            if (dash > 0)
            {
                if (!int.TryParse(part[..dash], out start)
                    || !int.TryParse(part[(dash + 1)..], out end))
                    throw CfBadRange(raw, pageCount);
            }
            else if (int.TryParse(part, out start)) end = start;
            else throw CfBadRange(raw, pageCount);
            if (start < 1 || end < start || end > pageCount)
                throw CfBadRange(raw, pageCount);
            ranges.Add((start, end));
            totalPages += end - start + 1;
            if (ranges.Count > 1000 || totalPages > 5000)
                throw new InvalidOperationException(L.T(
                    "النطاقات كتير أوي (الحد 1000 نطاق و5000 صفحة).",
                    "Too many ranges (limit 1000 ranges and 5000 pages)."));
        }
        if (ranges.Count == 0) throw CfBadRange(text, pageCount);
        return ranges;
    }

    private static InvalidOperationException CfBadRange(string raw, int pageCount) =>
        new(L.T($"نطاق غير صالح: «{raw}». الصفحات من 1 لـ{pageCount}، مثال: 1-3,5,8-10",
                $"Invalid range: “{raw}”. Pages are 1 to {pageCount}, example: 1-3,5,8-10"));

    private static List<string> CfSplitPdf(string file, string destFolder,
        List<(int Start, int End)> ranges)
    {
        string stem = Path.GetFileNameWithoutExtension(file);
        bool overlap = ranges.Sum(r => r.End - r.Start + 1)
            != ranges.SelectMany(r => Enumerable.Range(r.Start, r.End - r.Start + 1))
                .Distinct().Count();
        var outputs = new List<string>();
        PdfDocument? shared = overlap
            ? null : PdfReader.Open(file, PdfDocumentOpenMode.Import);
        try
        {
            foreach (var (start, end) in ranges)
            {
                PdfDocument input = shared ?? PdfReader.Open(file, PdfDocumentOpenMode.Import);
                try
                {
                    using var output = new PdfDocument();
                    for (int page = start; page <= end; page++)
                        output.AddPage(input.Pages[page - 1]);
                    string name = start == end
                        ? $"{stem}-p{start:000}.pdf"
                        : $"{stem}-p{start:000}-{end:000}.pdf";
                    string dest = CfUniquePath(destFolder, name);
                    output.Save(dest);
                    outputs.Add(dest);
                }
                finally
                {
                    if (shared == null) input.Dispose();
                }
            }
        }
        finally { shared?.Dispose(); }
        return outputs;
    }

    private static string CfImagesToPdf(string[] files, string destFolder, bool a4)
    {
        using var doc = new PdfDocument();
        var streams = new List<MemoryStream>();
        var images = new List<XImage>();
        try
        {
            foreach (string file in files)
            {
                XImage image;
                int orientation = CfImageOrientation(file);
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (orientation <= 1 && ext is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif")
                {
                    image = XImage.FromFile(file); // no re-encode, no quality loss
                }
                else
                {
                    // Re-encode so EXIF orientation is baked in.
                    using var bitmap = CfLoadOrientedBitmap(file, out _);
                    var stream = new MemoryStream();
                    bool alpha = ext == ".png";
                    if (alpha) bitmap.Save(stream, ImageFormat.Png);
                    else CfSaveJpegToStream(bitmap, stream, 92);
                    stream.Position = 0;
                    streams.Add(stream);
                    image = XImage.FromStream(stream);
                }
                images.Add(image);
                if (image.PixelWidth < 1 || image.PixelHeight < 1
                    || image.PixelWidth > 30_000 || image.PixelHeight > 30_000)
                    throw new InvalidOperationException(L.T(
                        $"أبعاد صورة غير مدعومة: {Path.GetFileName(file)}",
                        $"Unsupported image dimensions: {Path.GetFileName(file)}"));
                var page = doc.AddPage();
                if (a4)
                {
                    bool landscape = image.PixelWidth > image.PixelHeight;
                    page.Width = XUnit.FromPoint(landscape ? 841.89 : 595.28);
                    page.Height = XUnit.FromPoint(landscape ? 595.28 : 841.89);
                    const double margin = 36;
                    double availW = page.Width.Point - margin * 2;
                    double availH = page.Height.Point - margin * 2;
                    double scale = Math.Min(availW / image.PixelWidth,
                        availH / image.PixelHeight);
                    double w = image.PixelWidth * scale;
                    double h = image.PixelHeight * scale;
                    using var gfx = XGraphics.FromPdfPage(page);
                    gfx.DrawImage(image, (page.Width.Point - w) / 2,
                        (page.Height.Point - h) / 2, w, h);
                }
                else
                {
                    // Page = image size at 96 dpi expressed in points.
                    double w = Math.Clamp(image.PixelWidth * 72.0 / 96.0, 36, 14_400);
                    double h = Math.Clamp(image.PixelHeight * 72.0 / 96.0, 36, 14_400);
                    page.Width = XUnit.FromPoint(w);
                    page.Height = XUnit.FromPoint(h);
                    using var gfx = XGraphics.FromPdfPage(page);
                    gfx.DrawImage(image, 0, 0, w, h);
                }
            }
            string dest = CfUniquePath(destFolder,
                $"images-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");
            doc.Save(dest);
            return dest;
        }
        finally
        {
            foreach (var image in images) image.Dispose();
            foreach (var stream in streams) stream.Dispose();
        }
    }

    // ---- Images: loading, saving, EXIF ----

    private static string CfOutputExtForImage(string ext) =>
        ext.ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => ".jpg",
            ".png" => ".png",
            ".bmp" => ".bmp",
            _ => ".png" // gif/tiff/etc: first frame as PNG
        };

    private static int CfImageOrientation(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var image = Image.FromStream(stream, false, false);
            return CfOrientationOf(image);
        }
        catch { return 1; }
    }

    private static int CfOrientationOf(Image image)
    {
        try
        {
            var item = image.PropertyItems.FirstOrDefault(p => p.Id == 0x0112);
            if (item?.Value is { Length: >= 2 })
                return BitConverter.ToUInt16(item.Value, 0);
        }
        catch { /* no EXIF */ }
        return 1;
    }

    /// <summary>Load a detached 32bpp bitmap with EXIF orientation applied.
    /// The copy carries no metadata, which is what strip/watermark need.</summary>
    private static Bitmap CfLoadOrientedBitmap(string path, out int propertyCount)
    {
        using var stream = File.OpenRead(path);
        using var image = Image.FromStream(stream, false, false);
        if (image.Width < 1 || image.Height < 1
            || image.Width > 30_000 || image.Height > 30_000
            || (long)image.Width * image.Height > 150_000_000)
            throw new InvalidOperationException(L.T(
                $"أبعاد صورة كبيرة أوي: {Path.GetFileName(path)}",
                $"Image dimensions too large: {Path.GetFileName(path)}"));
        propertyCount = image.PropertyItems.Length;
        int orientation = CfOrientationOf(image);
        var bitmap = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
        using (var gfx = Graphics.FromImage(bitmap))
        {
            gfx.Clear(Color.Transparent);
            gfx.DrawImage(image, 0, 0, image.Width, image.Height);
        }
        var flip = orientation switch
        {
            2 => RotateFlipType.RotateNoneFlipX,
            3 => RotateFlipType.Rotate180FlipNone,
            4 => RotateFlipType.RotateNoneFlipY,
            5 => RotateFlipType.Rotate90FlipX,
            6 => RotateFlipType.Rotate90FlipNone,
            7 => RotateFlipType.Rotate270FlipX,
            8 => RotateFlipType.Rotate270FlipNone,
            _ => RotateFlipType.RotateNoneFlipNone
        };
        if (flip != RotateFlipType.RotateNoneFlipNone) bitmap.RotateFlip(flip);
        return bitmap;
    }

    private static void CfSaveBitmap(Bitmap bitmap, string dest, string ext)
    {
        // dest is a fresh unique path; CreateNew refuses to follow or
        // overwrite anything that appeared in the meantime.
        using var stream = new FileStream(dest, FileMode.CreateNew,
            FileAccess.Write, FileShare.None);
        switch (ext)
        {
            case ".jpg":
                // JPEG has no alpha: flatten on white first.
                using (var flat = new Bitmap(bitmap.Width, bitmap.Height,
                           PixelFormat.Format24bppRgb))
                {
                    using var gfx = Graphics.FromImage(flat);
                    gfx.Clear(Color.White);
                    gfx.DrawImage(bitmap, 0, 0, bitmap.Width, bitmap.Height);
                    CfSaveJpegToStream(flat, stream, 90);
                }
                break;
            case ".bmp":
                bitmap.Save(stream, ImageFormat.Bmp);
                break;
            default:
                bitmap.Save(stream, ImageFormat.Png);
                break;
        }
    }

    private static void CfSaveJpegToStream(Image image, Stream stream, long quality)
    {
        var codec = ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
        if (codec == null) { image.Save(stream, ImageFormat.Jpeg); return; }
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(
            System.Drawing.Imaging.Encoder.Quality, quality);
        image.Save(stream, codec, parameters);
    }

    private static void CfDrawWatermark(Bitmap bitmap, string text, int position)
    {
        using var gfx = Graphics.FromImage(bitmap);
        gfx.SmoothingMode = SmoothingMode.AntiAlias;
        gfx.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        float fontSize = Math.Clamp(bitmap.Width / 18f, 14f, 160f);
        using var font = new Font("Segoe UI", fontSize, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
        SizeF size = gfx.MeasureString(text, font);
        // Shrink to fit very long marks on narrow images.
        if (size.Width > bitmap.Width * 0.92f && size.Width > 0)
        {
            fontSize *= bitmap.Width * 0.92f / size.Width;
            using var smaller = new Font("Segoe UI", fontSize, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            CfDrawWatermarkText(gfx, bitmap, text, smaller, position);
            return;
        }
        CfDrawWatermarkText(gfx, bitmap, text, font, position);
    }

    private static void CfDrawWatermarkText(Graphics gfx, Bitmap bitmap,
        string text, Font font, int position)
    {
        SizeF size = gfx.MeasureString(text, font);
        float margin = Math.Max(10f, bitmap.Width / 50f);
        float x, y;
        switch (position)
        {
            case 1: x = margin; y = bitmap.Height - size.Height - margin; break;
            case 2: x = bitmap.Width - size.Width - margin; y = margin; break;
            case 3: x = margin; y = margin; break;
            case 4:
                gfx.TranslateTransform(bitmap.Width / 2f, bitmap.Height / 2f);
                gfx.RotateTransform(-30f);
                x = -size.Width / 2f; y = -size.Height / 2f;
                break;
            default:
                x = bitmap.Width - size.Width - margin;
                y = bitmap.Height - size.Height - margin;
                break;
        }
        float shadow = Math.Max(1f, font.Size / 18f);
        using var shadowBrush = new SolidBrush(Color.FromArgb(130, 0, 0, 0));
        using var brush = new SolidBrush(Color.FromArgb(175, 255, 255, 255));
        gfx.DrawString(text, font, shadowBrush, x + shadow, y + shadow);
        gfx.DrawString(text, font, brush, x, y);
    }

    private static readonly Dictionary<int, string> CfExifNames = new()
    {
        [0x0100] = "ImageWidth", [0x0101] = "ImageLength",
        [0x0102] = "BitsPerSample", [0x0103] = "Compression",
        [0x0106] = "PhotometricInterpretation", [0x010E] = "ImageDescription",
        [0x010F] = "Make (camera brand)", [0x0110] = "Model (camera)",
        [0x0112] = "Orientation", [0x011A] = "XResolution",
        [0x011B] = "YResolution", [0x0128] = "ResolutionUnit",
        [0x0131] = "Software", [0x0132] = "DateTime",
        [0x013B] = "Artist", [0x013E] = "WhitePoint",
        [0x013F] = "PrimaryChromaticities", [0x0211] = "YCbCrCoefficients",
        [0x0213] = "YCbCrPositioning", [0x0214] = "ReferenceBlackWhite",
        [0x02BC] = "XMP metadata", [0x4746] = "Rating",
        [0x829A] = "ExposureTime", [0x829D] = "FNumber",
        [0x8822] = "ExposureProgram", [0x8825] = "GPS IFD pointer",
        [0x8827] = "ISOSpeedRatings", [0x8830] = "SensitivityType",
        [0x9000] = "ExifVersion", [0x9003] = "DateTimeOriginal",
        [0x9004] = "DateTimeDigitized", [0x9101] = "ComponentsConfiguration",
        [0x9102] = "CompressedBitsPerPixel", [0x9201] = "ShutterSpeedValue",
        [0x9202] = "ApertureValue", [0x9203] = "BrightnessValue",
        [0x9204] = "ExposureBiasValue", [0x9205] = "MaxApertureValue",
        [0x9206] = "SubjectDistance", [0x9207] = "MeteringMode",
        [0x9208] = "LightSource", [0x9209] = "Flash",
        [0x920A] = "FocalLength", [0x9214] = "SubjectArea",
        [0x927C] = "MakerNote", [0x9286] = "UserComment",
        [0x9290] = "SubSecTime", [0x9291] = "SubSecTimeOriginal",
        [0x9292] = "SubSecTimeDigitized", [0xA000] = "FlashPixVersion",
        [0xA001] = "ColorSpace", [0xA002] = "PixelXDimension",
        [0xA003] = "PixelYDimension", [0xA004] = "RelatedSoundFile",
        [0xA005] = "Interoperability IFD pointer", [0xA20B] = "FlashEnergy",
        [0xA20E] = "FocalPlaneXResolution", [0xA20F] = "FocalPlaneYResolution",
        [0xA210] = "FocalPlaneResolutionUnit", [0xA214] = "SubjectLocation",
        [0xA215] = "ExposureIndex", [0xA217] = "SensingMethod",
        [0xA300] = "FileSource", [0xA301] = "SceneType",
        [0xA401] = "CustomRendered", [0xA402] = "ExposureMode",
        [0xA403] = "WhiteBalance", [0xA404] = "DigitalZoomRatio",
        [0xA405] = "FocalLengthIn35mmFilm", [0xA406] = "SceneCaptureType",
        [0xA407] = "GainControl", [0xA408] = "Contrast",
        [0xA409] = "Saturation", [0xA40A] = "Sharpness",
        [0xA40C] = "SubjectDistanceRange", [0xA420] = "ImageUniqueID",
        [0xA430] = "CameraOwnerName", [0xA431] = "BodySerialNumber",
        [0xA432] = "LensSpecification", [0xA433] = "LensMake",
        [0xA434] = "LensModel", [0xA435] = "LensSerialNumber",
        [0x8298] = "Copyright", [0x83BB] = "IPTC metadata",
        [0x8649] = "Photoshop IRB", [0x8769] = "Exif IFD pointer",
        [0x0000] = "GPSVersionID", [0x0001] = "GPSLatitudeRef",
        [0x0002] = "GPSLatitude", [0x0003] = "GPSLongitudeRef",
        [0x0004] = "GPSLongitude", [0x0005] = "GPSAltitudeRef",
        [0x0006] = "GPSAltitude", [0x0007] = "GPSTimeStamp",
        [0x0008] = "GPSSatellites", [0x0009] = "GPSStatus",
        [0x000A] = "GPSMeasureMode", [0x000B] = "GPSDOP",
        [0x000C] = "GPSSpeedRef", [0x000D] = "GPSSpeed",
        [0x000E] = "GPSTrackRef", [0x000F] = "GPSTrack",
        [0x0010] = "GPSImgDirectionRef", [0x0011] = "GPSImgDirection",
        [0x0012] = "GPSMapDatum", [0x0013] = "GPSDestLatitudeRef",
        [0x0014] = "GPSDestLatitude", [0x0015] = "GPSDestLongitudeRef",
        [0x0016] = "GPSDestLongitude", [0x0017] = "GPSDestBearingRef",
        [0x0018] = "GPSDestBearing", [0x0019] = "GPSDestDistanceRef",
        [0x001A] = "GPSDestDistance", [0x001B] = "GPSProcessingMethod",
        [0x001C] = "GPSAreaInformation", [0x001D] = "GPSDateStamp",
        [0x001E] = "GPSDifferential", [0x001F] = "GPSHPositioningError"
    };

    private static string CfExifValue(PropertyItem item)
    {
        byte[]? value = item.Value;
        if (value == null || value.Length == 0) return "—";
        try
        {
            switch (item.Type)
            {
                case 2: // ASCII
                    return CfTruncate(Encoding.ASCII.GetString(value)
                        .TrimEnd('\0').Trim(), 300);
                case 1: // BYTE
                case 7: // UNDEFINED: show as text when printable, else hex size
                    if (value.All(b => b is >= 32 and < 127))
                        return CfTruncate(Encoding.ASCII.GetString(value).Trim(), 300);
                    return L.T($"بيانات ثنائية ({value.Length} بايت)",
                               $"binary data ({value.Length} bytes)");
                case 3: // SHORT
                    return CfTruncate(string.Join(", ",
                        Enumerable.Range(0, Math.Min(value.Length / 2, 16))
                            .Select(i => BitConverter.ToUInt16(value, i * 2))), 300);
                case 4: // LONG
                    return CfTruncate(string.Join(", ",
                        Enumerable.Range(0, Math.Min(value.Length / 4, 16))
                            .Select(i => BitConverter.ToUInt32(value, i * 4))), 300);
                case 9: // SLONG
                    return CfTruncate(string.Join(", ",
                        Enumerable.Range(0, Math.Min(value.Length / 4, 16))
                            .Select(i => BitConverter.ToInt32(value, i * 4))), 300);
                case 5: // RATIONAL
                case 10: // SRATIONAL
                    var parts = new List<string>();
                    for (int i = 0; i + 8 <= value.Length && parts.Count < 8; i += 8)
                    {
                        long num = item.Type == 5
                            ? BitConverter.ToUInt32(value, i)
                            : BitConverter.ToInt32(value, i);
                        long den = item.Type == 5
                            ? BitConverter.ToUInt32(value, i + 4)
                            : BitConverter.ToInt32(value, i + 4);
                        parts.Add(den == 0
                            ? $"{num}/0"
                            : (num / (double)den).ToString("0.####",
                                CultureInfo.InvariantCulture));
                    }
                    return string.Join(", ", parts);
                default:
                    return L.T($"نوع غير معروف ({value.Length} بايت)",
                               $"unknown type ({value.Length} bytes)");
            }
        }
        catch { return "—"; }
    }

    private static string CfExifReport(string file)
    {
        using var stream = File.OpenRead(file);
        using var image = Image.FromStream(stream, false, false);
        string format = image.RawFormat.Guid == ImageFormat.Jpeg.Guid ? "JPEG"
            : image.RawFormat.Guid == ImageFormat.Png.Guid ? "PNG"
            : image.RawFormat.Guid == ImageFormat.Bmp.Guid ? "BMP"
            : image.RawFormat.Guid == ImageFormat.Gif.Guid ? "GIF"
            : image.RawFormat.Guid == ImageFormat.Tiff.Guid ? "TIFF"
            : image.RawFormat.ToString();
        var lines = new List<string>
        {
            $"{L.T("الملف", "File")}: {file}",
            $"{L.T("الحجم", "Size")}: {SystemInfo.FormatBytes(new FileInfo(file).Length)}",
            $"{L.T("الصيغة", "Format")}: {format}",
            $"{L.T("الأبعاد", "Dimensions")}: {image.Width}×{image.Height}",
            $"{L.T("الدقة", "Resolution")}: {image.HorizontalResolution:0}×{image.VerticalResolution:0} DPI",
            ""
        };
        var items = image.PropertyItems.OrderBy(p => p.Id).ToList();
        if (items.Count == 0)
        {
            lines.Add(L.T("مفيش بيانات EXIF في الصورة دي 🎉",
                          "This image has no EXIF data 🎉"));
            return Lines(lines);
        }
        bool hasGps = items.Any(p => p.Id <= 0x001F || p.Id == 0x8825);
        lines.Add(L.T($"عناصر البيانات الوصفية: {items.Count}",
                      $"Metadata items: {items.Count}"));
        foreach (var item in items.Take(200))
        {
            string name = CfExifNames.TryGetValue(item.Id, out string? known)
                ? known : $"Tag 0x{item.Id:X4}";
            lines.Add($"  {name}: {CfExifValue(item)}");
        }
        if (items.Count > 200)
            lines.Add(L.T($"…و{items.Count - 200} عنصر كمان.",
                          $"…and {items.Count - 200} more items."));
        if (hasGps)
            lines.Add("\n" + L.T(
                "⚠️ الصورة فيها بيانات موقع GPS. قبل ما تبعتها لحد، شيل البيانات بأداة «إزالة EXIF من نسخ صور».",
                "⚠️ This image contains GPS location data. Before sharing it, strip metadata with the “Strip EXIF from image copies” tool."));
        return Lines(lines);
    }

    private static string CfPaletteReport(string file)
    {
        using var bitmap = CfLoadOrientedBitmap(file, out _);
        double scale = Math.Min(1.0, 256.0 / Math.Max(bitmap.Width, bitmap.Height));
        int w = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
        int h = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
        using var small = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var gfx = Graphics.FromImage(small))
        {
            gfx.InterpolationMode = InterpolationMode.HighQualityBicubic;
            gfx.DrawImage(bitmap, 0, 0, w, h);
        }
        var buckets = new Dictionary<int, (long Count, long R, long G, long B)>();
        long sampled = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            Color pixel = small.GetPixel(x, y);
            if (pixel.A < 16) continue; // ignore (near-)transparent
            int key = ((pixel.R >> 4) << 8) | ((pixel.G >> 4) << 4) | (pixel.B >> 4);
            buckets.TryGetValue(key, out var bucket);
            buckets[key] = (bucket.Count + 1, bucket.R + pixel.R,
                bucket.G + pixel.G, bucket.B + pixel.B);
            sampled++;
        }
        if (sampled == 0)
            return L.T("الصورة شفافة بالكامل، مفيش ألوان تتقاس.",
                       "The image is fully transparent; no colors to measure.");
        var top = buckets.Values.OrderByDescending(b => b.Count).Take(12)
            .Select(b => (
                R: (int)Math.Round(b.R / (double)b.Count),
                G: (int)Math.Round(b.G / (double)b.Count),
                B: (int)Math.Round(b.B / (double)b.Count),
                Share: 100.0 * b.Count / sampled))
            .ToList();
        var lines = new List<string>
        {
            L.T($"لوحة ألوان {Path.GetFileName(file)} (أهم {top.Count} لون):",
                $"Color palette of {Path.GetFileName(file)} (top {top.Count} colors):"),
            ""
        };
        foreach (var color in top)
            lines.Add($"  ■ #{color.R:X2}{color.G:X2}{color.B:X2}  " +
                      $"RGB({color.R}, {color.G}, {color.B})  {color.Share:0.0}%");
        string dest = CfUniquePath(Path.GetDirectoryName(file)!,
            Path.GetFileNameWithoutExtension(file) + "-palette.txt");
        var fileLines = new List<string>
        {
            "; " + Path.GetFileName(file),
            "; HEX  RGB  share"
        };
        fileLines.AddRange(top.Select(c =>
            $"#{c.R:X2}{c.G:X2}{c.B:X2}  rgb({c.R},{c.G},{c.B})  {c.Share:0.0}%"));
        using (var stream = new FileStream(dest, FileMode.CreateNew,
                   FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(true)))
            writer.Write(string.Join("\r\n", fileLines));
        lines.Add("");
        lines.Add(L.T($"اتحفظت اللوحة في:\n{dest}", $"Palette saved to:\n{dest}"));
        return Lines(lines);
    }

    private static ulong CfDHash(string path)
    {
        using var bitmap = CfLoadOrientedBitmap(path, out _);
        using var small = new Bitmap(9, 8, PixelFormat.Format32bppArgb);
        using (var gfx = Graphics.FromImage(small))
        {
            gfx.InterpolationMode = InterpolationMode.HighQualityBicubic;
            gfx.Clear(Color.White);
            gfx.DrawImage(bitmap, 0, 0, 9, 8);
        }
        var gray = new double[9, 8];
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 9; x++)
        {
            Color pixel = small.GetPixel(x, y);
            gray[x, y] = 0.299 * pixel.R + 0.587 * pixel.G + 0.114 * pixel.B;
        }
        ulong hash = 0;
        int bit = 0;
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++, bit++)
            if (gray[x, y] > gray[x + 1, y]) hash |= 1UL << bit;
        return hash;
    }

    private static string CfSimilarImagesReport(string folder, int threshold)
    {
        var imageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".jpg", ".jpeg", ".png", ".bmp", ".gif" };
        var files = new List<string>();
        int scanned = 0, skipped = 0;
        bool truncated = false;
        foreach (string path in FileTools.SafeEnumerateFiles(folder))
        {
            if (++scanned > 200_000) { truncated = true; break; }
            if (!imageExts.Contains(Path.GetExtension(path))) continue;
            if (CfIsReparse(path)) { skipped++; continue; }
            try
            {
                if (new FileInfo(path).Length > 50L * 1024 * 1024) { skipped++; continue; }
            }
            catch { skipped++; continue; }
            files.Add(path);
            if (files.Count >= 2000) { truncated = true; break; }
        }
        files.Sort(StringComparer.OrdinalIgnoreCase);
        if (files.Count < 2)
            return L.T($"لقينا {files.Count} صورة بس في المجلد (JPG/PNG/BMP/GIF). محتاجين صورتين على الأقل للمقارنة.",
                       $"Found only {files.Count} image(s) in the folder (JPG/PNG/BMP/GIF). At least two are needed to compare.");
        var hashes = new ulong?[files.Count];
        for (int i = 0; i < files.Count; i++)
        {
            try { hashes[i] = CfDHash(files[i]); }
            catch { skipped++; }
        }
        // Union-find over pairs within the Hamming threshold.
        var parent = Enumerable.Range(0, files.Count).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        var closest = new Dictionary<(int, int), int>();
        for (int i = 0; i < files.Count; i++)
        {
            if (hashes[i] == null) continue;
            for (int j = i + 1; j < files.Count; j++)
            {
                if (hashes[j] == null) continue;
                int distance = BitOperations.PopCount(hashes[i]!.Value ^ hashes[j]!.Value);
                if (distance > threshold) continue;
                closest[(i, j)] = distance;
                int rootI = Find(i), rootJ = Find(j);
                if (rootI != rootJ) parent[rootJ] = rootI;
            }
        }
        var groups = Enumerable.Range(0, files.Count)
            .Where(i => hashes[i] != null)
            .GroupBy(Find)
            .Where(g => g.Count() > 1)
            .Select(g => g.OrderBy(i => i).ToList())
            .OrderByDescending(g => g.Count)
            .ToList();
        var lines = new List<string>
        {
            L.T($"اتفحصت {files.Count} صورة. مجموعات متشابهة: {groups.Count} (حد التشابه {threshold}/64). تقرير بس — مفيش حذف.",
                $"Checked {files.Count} images. Similar groups: {groups.Count} (threshold {threshold}/64). Report only — nothing deleted.")
        };
        if (skipped > 0)
            lines.Add(L.T($"اتخطى {skipped} ملف (رابط، كبير أوي، أو مقدرناش نقراه).",
                          $"Skipped {skipped} files (link, too large, or unreadable)."));
        if (truncated)
            lines.Add(L.T("⚠️ الفحص وقف عند الحد الأقصى (2000 صورة)، ممكن يكون فيه صور تانية.",
                          "⚠️ Scan stopped at the safety limit (2000 images); more may exist."));
        int shown = 0;
        foreach (var group in groups)
        {
            if (++shown > 200)
            {
                lines.Add(L.T($"…و{groups.Count - 200} مجموعة كمان.",
                              $"…and {groups.Count - 200} more groups."));
                break;
            }
            lines.Add("");
            lines.Add(L.T($"--- مجموعة {shown} ({group.Count} صورة) ---",
                          $"--- Group {shown} ({group.Count} images) ---"));
            foreach (int i in group)
                lines.Add($"  {Path.GetRelativePath(folder, files[i])}  " +
                          $"({SystemInfo.FormatBytes(new FileInfo(files[i]).Length)})");
            var pairs = closest
                .Where(p => group.Contains(p.Key.Item1) && group.Contains(p.Key.Item2))
                .OrderBy(p => p.Value).Take(5);
            foreach (var pair in pairs)
                lines.Add(L.T(
                    $"    فرق بصري {pair.Value}/64 بين {Path.GetFileName(files[pair.Key.Item1])} و{Path.GetFileName(files[pair.Key.Item2])}",
                    $"    visual distance {pair.Value}/64 between {Path.GetFileName(files[pair.Key.Item1])} and {Path.GetFileName(files[pair.Key.Item2])}"));
        }
        if (groups.Count == 0)
            lines.Add(L.T("مفيش صور متشابهة بالدرجة دي 🎉",
                          "No similar images at this level 🎉"));
        return Lines(lines);
    }

    // ---- Shortcut (.lnk) parsing: pure managed, bounded, no COM ----

    private static bool CfTryU16(byte[] data, int offset, out int value)
    {
        value = 0;
        if (offset < 0 || offset + 2 > data.Length) return false;
        value = data[offset] | (data[offset + 1] << 8);
        return true;
    }

    private static bool CfTryU32(byte[] data, int offset, out uint value)
    {
        value = 0;
        if (offset < 0 || offset + 4 > data.Length) return false;
        value = BitConverter.ToUInt32(data, offset);
        return true;
    }

    private static string? CfReadAnsiZ(byte[] data, int start, int limit)
    {
        if (start < 0 || start >= limit || limit > data.Length) return null;
        int end = start;
        while (end < limit && data[end] != 0) end++;
        if (end == start) return null;
        // LinkInfo ANSI paths use the system code page; decode as
        // Windows-1256 (Arabic Windows) with replacement fallback.
        try { return CfDecode1256(data[start..end], strict: false); }
        catch { return Encoding.ASCII.GetString(data, start, end - start); }
    }

    private static string? CfReadUnicodeZ(byte[] data, int start, int limit)
    {
        if (start < 0 || start + 2 > limit || limit > data.Length) return null;
        int end = start;
        while (end + 2 <= limit && !(data[end] == 0 && data[end + 1] == 0)) end += 2;
        if (end == start) return null;
        return Encoding.Unicode.GetString(data, start, end - start);
    }

    /// <summary>Extract a shortcut target from the Shell Link binary format.
    /// Returns null when the target cannot be determined safely (network
    /// shortcuts, malformed files) — those are never reported as broken.</summary>
    private static string? CfParseLnkTarget(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length < 76 || info.Length > 5L * 1024 * 1024) return null;
            byte[] data = File.ReadAllBytes(path);
            // Header: size 0x4C then the Shell Link CLSID.
            if (BitConverter.ToUInt32(data, 0) != 0x4C) return null;
            byte[] clsid = { 0x01, 0x14, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00,
                             0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46 };
            for (int i = 0; i < clsid.Length; i++)
                if (data[4 + i] != clsid[i]) return null;
            if (!CfTryU32(data, 20, out uint flags)) return null;
            bool hasIdList = (flags & 0x01) != 0;
            bool hasLinkInfo = (flags & 0x02) != 0;
            bool isUnicode = (flags & 0x80) != 0;
            int offset = 76;
            if (hasIdList)
            {
                if (!CfTryU16(data, offset, out int idListSize)) return null;
                offset += 2 + idListSize;
                if (offset > data.Length) return null;
            }
            string? localBase = null;
            string? suffix = null;
            if (hasLinkInfo)
            {
                if (!CfTryU32(data, offset, out uint linkInfoSize)
                    || !CfTryU32(data, offset + 4, out uint headerSize)
                    || !CfTryU32(data, offset + 8, out uint linkInfoFlags))
                    return null;
                int limit = offset + (int)Math.Min(linkInfoSize, (uint)(data.Length - offset));
                if (linkInfoSize < 28 || limit <= offset) return null;
                if ((linkInfoFlags & 0x01) != 0) // VolumeIDAndLocalBasePath
                {
                    if (headerSize >= 0x24
                        && CfTryU32(data, offset + 28, out uint unicodeOffset)
                        && unicodeOffset > 0)
                        localBase = CfReadUnicodeZ(data, offset + (int)unicodeOffset, limit);
                    if (localBase == null
                        && CfTryU32(data, offset + 16, out uint ansiOffset)
                        && ansiOffset > 0)
                        localBase = CfReadAnsiZ(data, offset + (int)ansiOffset, limit);
                    if (headerSize >= 0x24
                        && CfTryU32(data, offset + 32, out uint suffixUnicode)
                        && suffixUnicode > 0)
                        suffix = CfReadUnicodeZ(data, offset + (int)suffixUnicode, limit);
                    if (suffix == null
                        && CfTryU32(data, offset + 24, out uint suffixAnsi)
                        && suffixAnsi > 0)
                        suffix = CfReadAnsiZ(data, offset + (int)suffixAnsi, limit);
                }
                offset = limit;
            }
            // StringData, in fixed flag order.
            string? relativePath = null;
            foreach (uint flag in new uint[] { 0x04, 0x08, 0x10, 0x20, 0x40 })
            {
                if ((flags & flag) == 0) continue;
                if (!CfTryU16(data, offset, out int charCount)) return null;
                offset += 2;
                int byteCount = isUnicode ? charCount * 2 : charCount;
                if (offset + byteCount > data.Length) return null;
                if (flag == 0x08 && charCount > 0)
                {
                    relativePath = isUnicode
                        ? Encoding.Unicode.GetString(data, offset, byteCount)
                        : CfDecode1256(data[offset..(offset + byteCount)], strict: false);
                }
                offset += byteCount;
            }
            string? target = null;
            if (!string.IsNullOrWhiteSpace(localBase))
            {
                target = localBase.Trim();
                if (!string.IsNullOrWhiteSpace(suffix))
                {
                    string cleanSuffix = suffix.Trim().TrimStart('\\');
                    if (cleanSuffix.Length > 0
                        && !target.EndsWith(cleanSuffix, StringComparison.OrdinalIgnoreCase))
                        target = Path.Combine(target, cleanSuffix);
                }
            }
            else if (!string.IsNullOrWhiteSpace(relativePath))
            {
                string linkDir = Path.GetDirectoryName(Path.GetFullPath(path))!;
                target = Path.GetFullPath(Path.Combine(linkDir, relativePath.Trim()));
            }
            if (string.IsNullOrWhiteSpace(target)) return null;
            target = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
            // Only plain local paths are judged; anything else is unknown.
            if (!Path.IsPathFullyQualified(target)) return null;
            return target;
        }
        catch { return null; }
    }

    // ---- Folder compare ----

    private static CfFolderScan CfScanFolder(string folder)
    {
        var scan = new CfFolderScan();
        int count = 0;
        foreach (string path in FileTools.SafeEnumerateFiles(folder))
        {
            if (++count > 200_000) { scan.Truncated = true; break; }
            try
            {
                var info = new FileInfo(path);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                    scan.ReparseFiles++;
                string relative = Path.GetRelativePath(folder, path);
                scan.Files[relative] = (info.Length, path);
            }
            catch { /* vanished or denied */ }
        }
        return scan;
    }

    private static string CfCompareReport(string folderA, string folderB,
        CfFolderScan scanA, CfFolderScan scanB, bool hash)
    {
        var onlyA = scanA.Files.Keys.Where(k => !scanB.Files.ContainsKey(k))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        var onlyB = scanB.Files.Keys.Where(k => !scanA.Files.ContainsKey(k))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        var differentSize = new List<string>();
        var identical = new List<string>();
        var differentContent = new List<string>();
        var sameSizeNotHashed = new List<string>();
        int hashSkipped = 0;
        foreach (string key in scanA.Files.Keys
                     .Where(scanB.Files.ContainsKey)
                     .OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var a = scanA.Files[key];
            var b = scanB.Files[key];
            if (a.Size != b.Size) { differentSize.Add(key); continue; }
            if (!hash || a.Size == 0) { sameSizeNotHashed.Add(key); continue; }
            if (CfIsReparse(a.Full) || CfIsReparse(b.Full))
            { hashSkipped++; sameSizeNotHashed.Add(key); continue; }
            try
            {
                if (FileTools.Sha256File(a.Full) == FileTools.Sha256File(b.Full))
                    identical.Add(key);
                else differentContent.Add(key);
            }
            catch { hashSkipped++; sameSizeNotHashed.Add(key); }
        }
        var lines = new List<string>
        {
            $"{L.T("المجلد الأول", "First folder")}: {folderA} ({scanA.Files.Count} {L.T("ملف", "files")})",
            $"{L.T("المجلد التاني", "Second folder")}: {folderB} ({scanB.Files.Count} {L.T("ملف", "files")})",
            ""
        };
        void Section(string titleAr, string titleEn, List<string> items,
            Func<string, string>? detail = null)
        {
            lines.Add($"== {L.T(titleAr, titleEn)}: {items.Count} ==");
            foreach (string item in items.Take(300))
                lines.Add("  " + item + (detail == null ? "" : detail(item)));
            if (items.Count > 300)
                lines.Add(L.T($"  …و{items.Count - 300} كمان.", $"  …and {items.Count - 300} more."));
            lines.Add("");
        }
        Section("موجود في الأول بس", "Only in first", onlyA,
            k => $"  ({SystemInfo.FormatBytes(scanA.Files[k].Size)})");
        Section("موجود في التاني بس", "Only in second", onlyB,
            k => $"  ({SystemInfo.FormatBytes(scanB.Files[k].Size)})");
        Section("نفس الاسم، حجم مختلف", "Same name, different size", differentSize,
            k => $"  ({SystemInfo.FormatBytes(scanA.Files[k].Size)} ≠ {SystemInfo.FormatBytes(scanB.Files[k].Size)})");
        if (hash)
        {
            Section("متطابق بالبصمة", "Identical by hash", identical);
            Section("نفس الحجم، محتوى مختلف", "Same size, different content", differentContent);
        }
        Section(hash ? "نفس الحجم (مقدرناش نبصمها)" : "نفس الاسم والحجم (من غير بصمة)",
            hash ? "Same size (could not hash)" : "Same name and size (not hashed)",
            sameSizeNotHashed);
        if (hashSkipped > 0)
            lines.Add(L.T($"اتخطى بصمة {hashSkipped} ملف (رابط أو مقفول).",
                          $"Skipped hashing {hashSkipped} files (link or locked)."));
        if (scanA.Truncated || scanB.Truncated)
            lines.Add(L.T("⚠️ فحص مجلد وقف عند حد 200000 ملف، النتيجة ممكن تكون ناقصة.",
                          "⚠️ A folder scan stopped at the 200,000-file limit; results may be incomplete."));
        if (scanA.ReparseFiles + scanB.ReparseFiles > 0)
            lines.Add(L.T($"فيه {scanA.ReparseFiles + scanB.ReparseFiles} رابط (link) اتحسب بالاسم والحجم بس وماتتبعش.",
                          $"{scanA.ReparseFiles + scanB.ReparseFiles} links were counted by name/size only and not followed."));
        return Lines(lines);
    }

    // ---- Split / join with manifest ----

    private static string CfSplitFile(string file, string destFolder, long partSize)
    {
        string originalName = Path.GetFileName(file);
        string outFolder = CfUniquePath(destFolder,
            Path.GetFileNameWithoutExtension(file) + "-parts");
        Directory.CreateDirectory(outFolder);
        var parts = new List<CfPartInfo>();
        long total = 0;
        string wholeHash;
        using (var source = new FileStream(file, FileMode.Open, FileAccess.Read,
                   FileShare.Read, 1024 * 1024))
        using (var whole = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            byte[] buffer = new byte[1024 * 1024];
            int index = 0;
            while (true)
            {
                string partName = $"{originalName}.part{++index:000}";
                string partPath = Path.Combine(outFolder, partName);
                long partBytes = 0;
                using var partHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using (var partStream = new FileStream(partPath, FileMode.CreateNew,
                           FileAccess.Write, FileShare.None, 1024 * 1024))
                {
                    while (partBytes < partSize)
                    {
                        int wanted = (int)Math.Min(buffer.Length, partSize - partBytes);
                        int read = source.Read(buffer, 0, wanted);
                        if (read == 0) break;
                        partStream.Write(buffer, 0, read);
                        partHash.AppendData(buffer, 0, read);
                        whole.AppendData(buffer, 0, read);
                        partBytes += read;
                    }
                }
                if (partBytes == 0)
                {
                    // Exact multiple of the part size: drop the empty tail
                    // part we just created (our own file, still empty).
                    try { File.Delete(partPath); } catch { /* leave it */ }
                    break;
                }
                total += partBytes;
                parts.Add(new CfPartInfo(partName, partBytes,
                    Convert.ToHexString(partHash.GetHashAndReset()).ToLowerInvariant()));
                if (partBytes < partSize) break;
            }
            wholeHash = Convert.ToHexString(whole.GetHashAndReset()).ToLowerInvariant();
        }
        string manifestName = originalName + ".manifest.json";
        string manifestPath = Path.Combine(outFolder, manifestName);
        var manifest = new
        {
            Format = "DjnSplitManifest",
            Version = 1,
            OriginalFileName = originalName,
            OriginalSize = total,
            OriginalSha256 = wholeHash,
            PartSize = partSize,
            CreatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ",
                CultureInfo.InvariantCulture),
            Parts = parts.Select(p => new
            {
                FileName = p.FileName,
                Size = p.Size,
                Sha256 = p.Sha256
            }).ToArray()
        };
        using (var stream = new FileStream(manifestPath, FileMode.CreateNew,
                   FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            writer.Write(JsonSerializer.Serialize(manifest,
                new JsonSerializerOptions { WriteIndented = true }));
        return L.T(
            $"✅ اتقسم «{originalName}» ({SystemInfo.FormatBytes(total)}) لـ{parts.Count} جزء في:\n{outFolder}\nالـmanifest: {manifestPath}\nبصمة الملف الأصلي SHA-256:\n{wholeHash}\nللتجميع استخدم أداة «تجميع أجزاء ملف» واختار الـmanifest.",
            $"✅ Split “{originalName}” ({SystemInfo.FormatBytes(total)}) into {parts.Count} parts in:\n{outFolder}\nManifest: {manifestPath}\nOriginal SHA-256:\n{wholeHash}\nTo reassemble, use the “Join file parts” tool and pick the manifest.");
    }

    private static bool CfIsPlainFileName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name == Path.GetFileName(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && name is not "." and not "..";

    private static bool CfIsSha256Hex(string? text) =>
        text is { Length: 64 } && text.All(c =>
            c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');

    private static CfManifestPlan CfReadManifest(string manifestPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var root = doc.RootElement;
        string? GetString(string name) =>
            root.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        string? originalName = GetString("OriginalFileName");
        string? originalHash = GetString("OriginalSha256");
        if (!CfIsPlainFileName(originalName) || !CfIsSha256Hex(originalHash)
            || !root.TryGetProperty("OriginalSize", out var sizeElement)
            || !sizeElement.TryGetInt64(out long originalSize) || originalSize < 0
            || !root.TryGetProperty("Parts", out var partsElement)
            || partsElement.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException(L.T(
                "ملف الـmanifest مش سليم أو مش بتاع تقسيم ملفات.",
                "The manifest is invalid or not a file-split manifest."));
        var parts = new List<CfPartInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in partsElement.EnumerateArray())
        {
            if (parts.Count >= 10_000)
                throw new InvalidOperationException(L.T(
                    "عدد الأجزاء في الـmanifest أكتر من حد 10000.",
                    "The manifest lists more than the 10000-part limit."));
            string? name = element.TryGetProperty("FileName", out var nameElement)
                && nameElement.ValueKind == JsonValueKind.String
                ? nameElement.GetString() : null;
            string? hash = element.TryGetProperty("Sha256", out var hashElement)
                && hashElement.ValueKind == JsonValueKind.String
                ? hashElement.GetString() : null;
            if (!CfIsPlainFileName(name) || !CfIsSha256Hex(hash)
                || !element.TryGetProperty("Size", out var partSizeElement)
                || !partSizeElement.TryGetInt64(out long partSize) || partSize < 0
                || !seen.Add(name!))
                throw new InvalidOperationException(L.T(
                    "فيه جزء غير صالح في الـmanifest (اسم أو حجم أو بصمة).",
                    "The manifest contains an invalid part (name, size or hash)."));
            parts.Add(new CfPartInfo(name!, partSize, hash!.ToLowerInvariant()));
        }
        if (parts.Count == 0 || parts.Sum(p => p.Size) != originalSize)
            throw new InvalidOperationException(L.T(
                "مجموع أحجام الأجزاء مش قد حجم الملف الأصلي في الـmanifest.",
                "Part sizes do not add up to the original size in the manifest."));
        return new CfManifestPlan(originalName!, originalSize,
            originalHash!.ToLowerInvariant(), parts);
    }

    private static string CfJoinParts(string manifestPath, CfManifestPlan plan,
        string destFolder)
    {
        string partsFolder = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
        // Verify every part before writing anything.
        var problems = new List<string>();
        foreach (var part in plan.Parts)
        {
            string partPath = Path.Combine(partsFolder, part.FileName);
            if (!File.Exists(partPath))
            {
                problems.Add(L.T($"{part.FileName}: مش موجود", $"{part.FileName}: missing"));
                continue;
            }
            if (CfIsReparse(partPath))
            {
                problems.Add(L.T($"{part.FileName}: رابط (link) مش هنتبعه",
                                 $"{part.FileName}: is a link, will not follow"));
                continue;
            }
            if (new FileInfo(partPath).Length != part.Size)
            {
                problems.Add(L.T($"{part.FileName}: الحجم مختلف عن الـmanifest",
                                 $"{part.FileName}: size differs from manifest"));
                continue;
            }
            string hash;
            try { hash = FileTools.Sha256File(partPath); }
            catch (Exception ex)
            {
                problems.Add($"{part.FileName}: {ex.Message}");
                continue;
            }
            if (!string.Equals(hash, part.Sha256, StringComparison.OrdinalIgnoreCase))
                problems.Add(L.T($"{part.FileName}: البصمة مختلفة — الجزء تالف أو متبدل",
                                 $"{part.FileName}: hash mismatch — part is damaged or replaced"));
        }
        if (problems.Count > 0)
            return L.T("⚠️ وقفنا قبل التجميع، مفيش ملف اتعمل. المشاكل:\n",
                       "⚠️ Stopped before joining; no file was created. Problems:\n")
                + Lines(problems.Take(50).Select(p => "  " + p));
        string dest = CfUniquePath(destFolder, plan.OriginalFileName);
        long written = 0;
        string wholeHash;
        try
        {
            using var output = new FileStream(dest, FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 1024 * 1024);
            using var whole = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[1024 * 1024];
            foreach (var part in plan.Parts)
            {
                using var source = new FileStream(
                    Path.Combine(partsFolder, part.FileName),
                    FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024);
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    whole.AppendData(buffer, 0, read);
                    written += read;
                }
            }
            wholeHash = Convert.ToHexString(whole.GetHashAndReset()).ToLowerInvariant();
        }
        catch
        {
            // Remove only the partial output we just created.
            try { if (File.Exists(dest)) File.Delete(dest); } catch { /* keep */ }
            throw;
        }
        if (written != plan.OriginalSize
            || !string.Equals(wholeHash, plan.OriginalSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(dest); } catch { /* keep */ }
            return L.T("⚠️ بصمة الملف المجمّع مش مطابقة للأصلي، فحذفنا الناتج. الأجزاء زي ما هي.",
                       "⚠️ Joined file hash does not match the original, so the output was removed. Parts are untouched.");
        }
        return L.T(
            $"✅ اتجمّع «{plan.OriginalFileName}» ({SystemInfo.FormatBytes(written)}) من {plan.Parts.Count} جزء، وكل البصمات مطابقة:\n{dest}",
            $"✅ Joined “{plan.OriginalFileName}” ({SystemInfo.FormatBytes(written)}) from {plan.Parts.Count} parts; all hashes match:\n{dest}");
    }

    // ---- Archives ----

    private static string CfArchiveReport(string file)
    {
        using var archive = ArchiveFactory.OpenArchive(file);
        var lines = new List<string>();
        long totalSize = 0, totalCompressed = 0;
        int files = 0, dirs = 0, encrypted = 0, shown = 0;
        bool truncated = false;
        foreach (var entry in archive.Entries)
        {
            if (files + dirs >= 200_000) { truncated = true; break; }
            if (entry.IsDirectory) { dirs++; continue; }
            files++;
            totalSize += Math.Max(0, entry.Size);
            totalCompressed += Math.Max(0, entry.CompressedSize);
            if (entry.IsEncrypted) encrypted++;
            if (shown < 1000)
            {
                shown++;
                string date = entry.LastModifiedTime?.ToString("yyyy-MM-dd HH:mm",
                    CultureInfo.InvariantCulture) ?? "—";
                lines.Add($"  {SystemInfo.FormatBytes(Math.Max(0, entry.Size)),12}  {date}  " +
                          CfTruncate(entry.Key ?? "?", 200)
                          + (entry.IsEncrypted ? "  🔒" : ""));
            }
        }
        var header = new List<string>
        {
            $"{L.T("الأرشيف", "Archive")}: {file}",
            $"{L.T("النوع", "Type")}: {archive.Type}",
            $"{L.T("الحجم على القرص", "Size on disk")}: {SystemInfo.FormatBytes(new FileInfo(file).Length)}",
            L.T($"ملفات: {files} — مجلدات: {dirs} — الحجم بعد الفك: {SystemInfo.FormatBytes(totalSize)} — مضغوط: {SystemInfo.FormatBytes(totalCompressed)}",
                $"Files: {files} — folders: {dirs} — uncompressed: {SystemInfo.FormatBytes(totalSize)} — compressed: {SystemInfo.FormatBytes(totalCompressed)}"),
            ""
        };
        if (encrypted > 0)
            header.Add(L.T($"🔒 فيه {encrypted} ملف مشفر بكلمة سر.",
                           $"🔒 {encrypted} files are password-encrypted."));
        header.AddRange(lines);
        if (files > shown)
            header.Add(L.T($"…و{files - shown} ملف كمان مش معروضين.",
                           $"…and {files - shown} more files not shown."));
        if (truncated)
            header.Add(L.T("⚠️ العرض وقف عند حد 200000 عنصر.",
                           "⚠️ Listing stopped at the 200,000-entry limit."));
        header.Add("");
        header.Add(L.T("ده عرض للمحتويات بس — سلامة الملفات جوه الأرشيف ما اتفحصتش.",
                       "This is a contents listing only — file integrity inside the archive was not verified."));
        return Lines(header);
    }

    private static CfTarPlanResult CfTarPlan(string folder)
    {
        var files = new List<string>();
        long total = 0;
        int skippedReparse = 0, scanned = 0;
        bool truncated = false;
        foreach (string path in FileTools.SafeEnumerateFiles(folder))
        {
            if (++scanned > 200_000 || files.Count >= 100_000)
            { truncated = true; break; }
            if (CfIsReparse(path)) { skippedReparse++; continue; }
            try
            {
                long size = new FileInfo(path).Length;
                if (total + size > 20L * 1024 * 1024 * 1024)
                {
                    throw new InvalidOperationException(L.T(
                        "المجلد أكبر من حد 20 جيجا للأرشيف الواحد.",
                        "Folder exceeds the 20 GB single-archive limit."));
                }
                total += size;
                files.Add(path);
            }
            catch (InvalidOperationException) { throw; }
            catch { /* vanished or denied */ }
        }
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return new CfTarPlanResult(files, total, skippedReparse, truncated);
    }

    private static string CfCreateTarGz(string folder, string destFolder,
        CfTarPlanResult plan)
    {
        string folderName = new DirectoryInfo(folder).Name;
        string dest = CfUniquePath(destFolder,
            $"{folderName}-{DateTime.Now:yyyyMMdd-HHmmss}.tar.gz");
        int written = 0, failed = 0;
        using (var stream = new FileStream(dest, FileMode.CreateNew,
                   FileAccess.Write, FileShare.None, 1024 * 1024))
        using (var writer = WriterFactory.OpenWriter(stream, ArchiveType.Tar,
                   new WriterOptions(CompressionType.GZip)))
        {
            foreach (string path in plan.Files)
            {
                try
                {
                    if (CfIsReparse(path)) { failed++; continue; }
                    string key = folderName + "/"
                        + Path.GetRelativePath(folder, path).Replace('\\', '/');
                    using var source = new FileStream(path, FileMode.Open,
                        FileAccess.Read, FileShare.Read, 1024 * 1024);
                    writer.Write(key, source, File.GetLastWriteTime(path));
                    written++;
                }
                catch { failed++; }
            }
        }
        if (written == 0)
        {
            try { File.Delete(dest); } catch { /* keep */ }
            return L.T("⚠️ مقدرناش نكتب أي ملف في الأرشيف، فحذفنا الناتج الفارغ.",
                       "⚠️ Could not write any file into the archive; the empty output was removed.");
        }
        return L.T(
            $"✅ اتعمل أرشيف TAR.GZ فيه {written} ملف ({SystemInfo.FormatBytes(new FileInfo(dest).Length)}):\n{dest}",
            $"✅ Created TAR.GZ archive with {written} files ({SystemInfo.FormatBytes(new FileInfo(dest).Length)}):\n{dest}")
            + (failed > 0
                ? "\n" + L.T($"⚠️ فشل أو اتخطى {failed} ملف (رابط أو مقفول).",
                             $"⚠️ {failed} files failed or were skipped (link or locked).")
                : "")
            + (plan.Truncated
                ? "\n" + L.T("⚠️ الفحص وقف عند الحد الأقصى، ممكن يكون فيه ملفات بره الأرشيف.",
                             "⚠️ Scan stopped at the safety limit; some files may be missing from the archive.")
                : "")
            + "\n" + L.T("ملحوظة: المجلدات الفارغة مش بتتحفظ في الأرشيف.",
                         "Note: empty folders are not stored in the archive.");
    }

    // ---- Text encoding conversion (Windows-1256 via kernel32, no package) ----

    [DllImport("kernel32.dll", EntryPoint = "MultiByteToWideChar",
        CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int CfMultiByteToWideChar(uint codePage, uint flags,
        byte[] multiByte, int multiByteCount, char[]? wideChar, int wideCharCount);

    [DllImport("kernel32.dll", EntryPoint = "WideCharToMultiByte",
        CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int CfWideCharToMultiByte(uint codePage, uint flags,
        string wideChar, int wideCharCount, byte[]? multiByte, int multiByteCount,
        IntPtr defaultChar, out bool usedDefaultChar);

    private static string CfDecode1256(byte[] bytes, bool strict)
    {
        if (bytes.Length == 0) return "";
        const uint mbErrInvalidChars = 0x00000008;
        uint flags = strict ? mbErrInvalidChars : 0;
        int needed = CfMultiByteToWideChar(1256, flags, bytes, bytes.Length, null, 0);
        if (needed <= 0)
        {
            if (strict)
                throw new InvalidOperationException(L.T(
                    "الملف مش Windows-1256 سليم (فيه بايتات غير صالحة).",
                    "The file is not valid Windows-1256 (invalid bytes)."));
            needed = CfMultiByteToWideChar(1256, 0, bytes, bytes.Length, null, 0);
            if (needed <= 0) return Encoding.ASCII.GetString(bytes);
            flags = 0;
        }
        var chars = new char[needed];
        int written = CfMultiByteToWideChar(1256, flags, bytes, bytes.Length,
            chars, chars.Length);
        if (written <= 0)
            throw new InvalidOperationException(L.T(
                "فشل فك ترميز Windows-1256.", "Windows-1256 decoding failed."));
        return new string(chars, 0, written);
    }

    private static byte[] CfEncode1256(string text, out bool lossy)
    {
        lossy = false;
        if (text.Length == 0) return Array.Empty<byte>();
        const uint wcNoBestFitChars = 0x00000400;
        int needed = CfWideCharToMultiByte(1256, wcNoBestFitChars, text,
            text.Length, null, 0, IntPtr.Zero, out bool usedDefault);
        if (needed <= 0)
        {
            // Retry without the no-best-fit flag on older Windows builds.
            needed = CfWideCharToMultiByte(1256, 0, text, text.Length,
                null, 0, IntPtr.Zero, out usedDefault);
            if (needed <= 0)
                throw new InvalidOperationException(L.T(
                    "فشل الترميز إلى Windows-1256.", "Encoding to Windows-1256 failed."));
            var fallback = new byte[needed];
            int fallbackWritten = CfWideCharToMultiByte(1256, 0, text,
                text.Length, fallback, fallback.Length, IntPtr.Zero, out usedDefault);
            lossy = usedDefault;
            return fallback[..Math.Max(0, fallbackWritten)];
        }
        var bytes = new byte[needed];
        int written = CfWideCharToMultiByte(1256, wcNoBestFitChars, text,
            text.Length, bytes, bytes.Length, IntPtr.Zero, out usedDefault);
        if (written <= 0)
            throw new InvalidOperationException(L.T(
                "فشل الترميز إلى Windows-1256.", "Encoding to Windows-1256 failed."));
        lossy = usedDefault;
        return bytes[..written];
    }

    private static readonly string[] CfEncodingLabels =
        { "UTF-8", "UTF-8 with BOM", "UTF-16 LE", "UTF-16 BE", "Windows-1256" };

    private static CfEncodingResult CfConvertEncoding(string file, int source, int target)
    {
        byte[] bytes = File.ReadAllBytes(file);
        string targetLabel = CfEncodingLabels[target];
        string text;
        string sourceUsed;
        try
        {
            (text, sourceUsed) = CfDecodeText(bytes, source);
        }
        catch (Exception ex)
        {
            return new CfEncodingResult(null, "", targetLabel, false,
                L.T($"⚠️ مقدرناش نقرا الملف بالترميز المختار: {ex.Message}\nجرّب تختار ترميز المصدر يدويًا.",
                    $"⚠️ Could not read the file with the chosen encoding: {ex.Message}\nTry picking the source encoding manually."));
        }
        bool lossy = false;
        byte[] output;
        switch (target)
        {
            case 0:
                output = new UTF8Encoding(false).GetBytes(text);
                break;
            case 1:
                output = new UTF8Encoding(true).GetPreamble()
                    .Concat(new UTF8Encoding(false).GetBytes(text)).ToArray();
                break;
            case 2:
                output = new byte[] { 0xFF, 0xFE }
                    .Concat(Encoding.Unicode.GetBytes(text)).ToArray();
                break;
            case 3:
                output = new byte[] { 0xFE, 0xFF }
                    .Concat(Encoding.BigEndianUnicode.GetBytes(text)).ToArray();
                break;
            default:
                output = CfEncode1256(text, out lossy);
                break;
        }
        return new CfEncodingResult(output, sourceUsed, targetLabel, lossy, null);
    }

    /// <summary>source: 0 auto, 1 UTF-8, 2 UTF-16 LE, 3 UTF-16 BE, 4 Windows-1256.</summary>
    private static (string Text, string UsedLabel) CfDecodeText(byte[] bytes, int source)
    {
        bool HasBom(params byte[] bom) =>
            bytes.Length >= bom.Length && bytes.Take(bom.Length).SequenceEqual(bom);
        string StripBomChar(string text) =>
            text.StartsWith('\uFEFF') ? text[1..] : text;
        var strictUtf8 = new UTF8Encoding(false, true);
        switch (source)
        {
            case 1:
                return (StripBomChar(strictUtf8.GetString(
                    HasBom(0xEF, 0xBB, 0xBF) ? bytes[3..] : bytes)), "UTF-8");
            case 2:
                return (StripBomChar(new UnicodeEncoding(false, false, true).GetString(
                    HasBom(0xFF, 0xFE) ? bytes[2..] : bytes)), "UTF-16 LE");
            case 3:
                return (StripBomChar(new UnicodeEncoding(true, false, true).GetString(
                    HasBom(0xFE, 0xFF) ? bytes[2..] : bytes)), "UTF-16 BE");
            case 4:
                return (CfDecode1256(bytes, strict: true), "Windows-1256");
            default:
                if (HasBom(0xEF, 0xBB, 0xBF))
                    return (strictUtf8.GetString(bytes[3..]), "UTF-8 (BOM)");
                if (HasBom(0xFF, 0xFE))
                    return (new UnicodeEncoding(false, false, true)
                        .GetString(bytes[2..]), "UTF-16 LE (BOM)");
                if (HasBom(0xFE, 0xFF))
                    return (new UnicodeEncoding(true, false, true)
                        .GetString(bytes[2..]), "UTF-16 BE (BOM)");
                try { return (strictUtf8.GetString(bytes), "UTF-8"); }
                catch (DecoderFallbackException)
                {
                    return (CfDecode1256(bytes, strict: false),
                        L.T("Windows-1256 (تخمين — الملف مش UTF-8 سليم)",
                            "Windows-1256 (guessed — file is not valid UTF-8)"));
                }
        }
    }

    // ---- CSV / JSON ----

    private static List<List<string>> CfCsvParse(string text, char delimiter)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool inQuotes = false;
        bool cellStarted = false;
        void EndCell()
        {
            row.Add(cell.ToString());
            cell.Clear();
            cellStarted = false;
            if (row.Count > 1000)
                throw new InvalidOperationException(L.T(
                    "عدد الأعمدة أكتر من حد 1000.", "More than the 1000-column limit."));
        }
        void EndRow()
        {
            EndCell();
            rows.Add(row);
            row = new List<string>();
            if (rows.Count > 100_000)
                throw new InvalidOperationException(L.T(
                    "عدد الصفوف أكتر من حد 100000.", "More than the 100,000-row limit."));
        }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    { cell.Append('"'); i++; }
                    else inQuotes = false;
                }
                else cell.Append(c);
                continue;
            }
            if (c == '"' && !cellStarted && cell.Length == 0)
            {
                inQuotes = true;
                cellStarted = true;
            }
            else if (c == delimiter) EndCell();
            else if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                EndRow();
            }
            else if (c == '\n') EndRow();
            else { cell.Append(c); cellStarted = true; }
        }
        if (inQuotes)
            throw new InvalidOperationException(L.T(
                "ملف CSV فيه علامة تنصيص مفتوحة مش مقفولة.",
                "The CSV file has an unclosed quote."));
        if (cellStarted || cell.Length > 0 || row.Count > 0) EndRow();
        // Drop fully-empty trailing rows.
        while (rows.Count > 0 && rows[^1].All(c => c.Length == 0))
            rows.RemoveAt(rows.Count - 1);
        return rows;
    }

    private static string CfCsvEscape(string cell) =>
        cell.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0
            ? cell
            : "\"" + cell.Replace("\"", "\"\"") + "\"";

    private static string CfJsonCellText(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? "",
        JsonValueKind.Number => element.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        _ => JsonSerializer.Serialize(element, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder
                .UnsafeRelaxedJsonEscaping
        })
    };

    private static string CfConvertCsvJson(string file, string dest, bool toJson)
    {
        byte[] bytes = File.ReadAllBytes(file);
        var (text, encodingUsed) = CfDecodeText(bytes, 0);
        string report;
        if (toJson)
        {
            // Arabic Excel often exports semicolon CSV; detect the delimiter.
            string firstLine = text.Split('\n')[0];
            char delimiter = new[] { ',', ';', '\t' }
                .OrderByDescending(d => firstLine.Count(c => c == d)).First();
            var rows = CfCsvParse(text, delimiter);
            if (rows.Count == 0)
                return L.T("ملف CSV فارغ.", "The CSV file is empty.");
            int width = rows.Max(r => r.Count);
            var headers = new List<string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < width; i++)
            {
                string header = i < rows[0].Count ? rows[0][i].Trim() : "";
                if (header.Length == 0) header = $"col{i + 1}";
                string unique = header;
                int suffix = 2;
                while (!used.Add(unique)) unique = $"{header}_{suffix++}";
                headers.Add(unique);
            }
            var objects = new List<Dictionary<string, string>>();
            foreach (var row in rows.Skip(1))
            {
                var obj = new Dictionary<string, string>();
                for (int i = 0; i < width; i++)
                    obj[headers[i]] = i < row.Count ? row[i] : "";
                objects.Add(obj);
            }
            string json = JsonSerializer.Serialize(objects, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder
                    .UnsafeRelaxedJsonEscaping
            });
            using (var stream = new FileStream(dest, FileMode.CreateNew,
                       FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(json);
            report = L.T(
                $"✅ اتحوّل CSV إلى JSON: {objects.Count} صف و{width} عمود.\nالترميز المقروء: {encodingUsed} — الفاصل: «{(delimiter == '\t' ? "Tab" : delimiter.ToString())}»\nكل القيم نصوص زي ما هي في CSV (من غير تخمين أرقام).\n{dest}",
                $"✅ Converted CSV to JSON: {objects.Count} rows, {width} columns.\nRead encoding: {encodingUsed} — delimiter: “{(delimiter == '\t' ? "Tab" : delimiter.ToString())}”\nAll values stay text exactly as in the CSV (no number guessing).\n{dest}");
        }
        else
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var objects = new List<JsonElement>();
            bool arrayRows = false;
            if (root.ValueKind == JsonValueKind.Object) objects.Add(root);
            else if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in root.EnumerateArray())
                {
                    if (objects.Count >= 100_000)
                        throw new InvalidOperationException(L.T(
                            "عدد العناصر أكتر من حد 100000.",
                            "More than the 100,000-item limit."));
                    objects.Add(element);
                }
                arrayRows = objects.Count > 0
                    && objects.All(e => e.ValueKind == JsonValueKind.Array);
                if (objects.Count > 0 && !arrayRows
                    && objects.Any(e => e.ValueKind != JsonValueKind.Object))
                    return L.T("⚠️ الـJSON لازم يكون مصفوفة كائنات (أو كائن واحد، أو مصفوفة مصفوفات) عشان يتحوّل CSV.",
                               "⚠️ JSON must be an array of objects (or one object, or an array of arrays) to convert to CSV.");
            }
            else
            {
                return L.T("⚠️ الـJSON لازم يكون مصفوفة كائنات (أو كائن واحد، أو مصفوفة مصفوفات) عشان يتحوّل CSV.",
                           "⚠️ JSON must be an array of objects (or one object, or an array of arrays) to convert to CSV.");
            }
            if (objects.Count == 0)
                return L.T("مصفوفة JSON فارغة، مفيش حاجة تتحوّل.",
                           "The JSON array is empty; nothing to convert.");
            var csvLines = new List<string>();
            if (arrayRows)
            {
                int width = objects.Max(e => e.GetArrayLength());
                if (width > 1000)
                    return L.T("عدد الأعمدة أكتر من حد 1000.",
                               "More than the 1000-column limit.");
                csvLines.Add(string.Join(",", Enumerable.Range(1, width)
                    .Select(i => $"col{i}")));
                foreach (var element in objects)
                {
                    var cells = element.EnumerateArray().Select(CfJsonCellText).ToList();
                    while (cells.Count < width) cells.Add("");
                    csvLines.Add(string.Join(",", cells.Select(CfCsvEscape)));
                }
            }
            else
            {
                var headers = new List<string>();
                foreach (var obj in objects)
                foreach (var property in obj.EnumerateObject())
                    if (!headers.Contains(property.Name))
                    {
                        headers.Add(property.Name);
                        if (headers.Count > 1000)
                            return L.T("عدد الأعمدة أكتر من حد 1000.",
                                       "More than the 1000-column limit.");
                    }
                csvLines.Add(string.Join(",", headers.Select(CfCsvEscape)));
                foreach (var obj in objects)
                {
                    csvLines.Add(string.Join(",", headers.Select(header =>
                        CfCsvEscape(obj.TryGetProperty(header, out var value)
                            ? CfJsonCellText(value) : ""))));
                }
            }
            using (var stream = new FileStream(dest, FileMode.CreateNew,
                       FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(true)))
                writer.Write(string.Join("\r\n", csvLines));
            report = L.T(
                $"✅ اتحوّل JSON إلى CSV: {objects.Count} صف.\nاتحفظ بـUTF-8 مع BOM عشان العربي يظهر صح في إكسل، والقيم المتداخلة اتكتبت كـJSON جوه الخلية.\n{dest}",
                $"✅ Converted JSON to CSV: {objects.Count} rows.\nSaved as UTF-8 with BOM so Arabic shows correctly in Excel; nested values are written as JSON inside the cell.\n{dest}");
        }
        return report;
    }
}
