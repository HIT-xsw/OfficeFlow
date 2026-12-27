using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace OfficeFlow;

/// <summary>Follow OPC relationships instead of copying ZIP members by numeric filename.</summary>
internal static class PresentationPackage
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string Main = "ppt/presentation.xml";
    private const string Manifest = "[Content_Types].xml";
    private static string RelPath(string part) => part[..(part.LastIndexOf('/') + 1)] + "_rels/" + Path.GetFileName(part) + ".rels";
    private static string Resolve(string part, string target)
    {
        var root = new Uri("https://package.invalid/" + part);
        if (!Uri.TryCreate(root, target, out var resolved) || resolved.Host != root.Host || resolved.Scheme != root.Scheme ||
            resolved.Query != "" || resolved.Fragment != "" || target.Contains('\\'))
            throw new InvalidDataException("演示文稿的内部引用格式异常。");
        return resolved.AbsolutePath.TrimStart('/');
    }
    private static string Relative(string part, string target) =>
        new Uri("https://package.invalid/" + part).MakeRelativeUri(new Uri("https://package.invalid/" + target)).ToString();

    private static void Write(ZipArchive output, string name, XElement data)
    {
        using var file = output.CreateEntry(name).Open();
        data.Save(file, SaveOptions.DisableFormatting);
    }
    private static void Copy(ZipArchiveEntry e, ZipArchive output, string name)
    {
        using var file = output.CreateEntry(name, CompressionLevel.Fastest).Open();
        using var src = e.Open();
        src.CopyTo(file);
    }
    private static string Require(XElement node, XName name) => (string?)node.Attribute(name)
        ?? throw new InvalidDataException($"演示文稿缺少 {name.LocalName} 属性。");

    private sealed class Deck : IDisposable
    {
        internal readonly ZipArchive Zip;
        internal readonly XElement Presentation;
        internal readonly string[] Slides;
        internal readonly XElement Links;
        internal readonly (int Width, int Height) Dimensions;
        private readonly Dictionary<string, string> custom, defaults;
        internal ZipArchiveEntry Entry(string name) => Zip.GetEntry(name) ?? Zip.GetEntry(Uri.UnescapeDataString(name))
            ?? throw new InvalidDataException("演示文稿引用了不存在的部件：" + name);
        internal string Type(string name) => custom.GetValueOrDefault(name) ?? defaults.GetValueOrDefault(Path.GetExtension(name).TrimStart('.'))
            ?? throw new InvalidDataException("无法确认演示文稿部件的格式：" + name);
        internal Deck(string path)
        {
            if (!Path.GetExtension(path).Equals(".pptx", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请使用标准 PPTX 文件。");
            Zip = ZipFile.OpenRead(path);
            try
            {
                Notifications.ValidateOfficeCopy(path);
                Presentation = Notifications.ReadXml(Entry(Main)).Root!;
                if (Presentation.Name != P + "presentation") throw new InvalidDataException("仅支持标准演示文稿。");
                var manifest = Notifications.ReadXml(Entry(Manifest)).Root!;
                custom = manifest.Elements(Types + "Override").ToDictionary(x => Require(x, "PartName").TrimStart('/'), x => Require(x, "ContentType"));
                defaults = manifest.Elements(Types + "Default").ToDictionary(x => Require(x, "Extension"), x => Require(x, "ContentType"), StringComparer.OrdinalIgnoreCase);
                var size = Presentation.Element(P + "sldSz");
                Dimensions = ((int?)size?.Attribute("cx") ?? 9144000, (int?)size?.Attribute("cy") ?? 6858000);
                Links = Notifications.ReadXml(Entry(RelPath(Main))).Root!;
                var slideRels = Links.Elements().Where(x => Require(x,"Type") == R.NamespaceName + "/slide").ToDictionary(
                    x => Require(x,"Id"), x => Resolve(Main, Require(x,"Target")));
                Slides = Presentation.Element(P + "sldIdLst")?.Elements(P + "sldId")
                    .Select(x => slideRels[Require(x, R + "id")]).ToArray() ?? [];
                if (Slides.Length is 0 or > 500 || Slides.Distinct().Count() != Slides.Length)
                    throw new InvalidDataException("仅支持 1 至 500 页且无重复引用的演示文稿。");
                foreach (string s in Slides)
                {
                    _ = Entry(s);
                    if (!Notifications.ReadXml(Entry(RelPath(s))).Root!.Elements().Any(x => Require(x,"Type").EndsWith("/slideLayout")))
                        throw new InvalidDataException("幻灯片缺少版式引用，请先修复源文件。");
                }
            }
            catch { Zip.Dispose(); throw; }
        }
        public void Dispose() => Zip.Dispose();
    }

    internal static int Merge(string[] paths, string destination)
    {
        if (paths.Length is < 2 or > 100) throw new InvalidDataException("请按顺序选择 2 至 100 份 PPTX。");
        var decks = new List<Deck>();
        try
        {
            foreach (var path in paths)
            {
                decks.Add(new Deck(path));
                if (decks[^1].Dimensions != decks[0].Dimensions)
                    throw new InvalidDataException("幻灯片尺寸不同，请统一页面尺寸后合并，避免内容裁切。");
            }
            int count = decks.Sum(d => d.Slides.Length);
            if (count > 500) throw new InvalidDataException("合并后页数超过 500，请分批运行。");
            Build(decks.Select(d => (d, d.Slides)).ToList(), destination);
            return count;
        }
        finally { foreach (var deck in decks) deck.Dispose(); }
    }

    internal static string[] Split(string path, string stage, string prefix)
    {
        using var deck = new Deck(path);
        string[] result = new string[deck.Slides.Length];
        for (int i = 0; i < result.Length; i++)
        {
            Progress.Report("拆分幻灯片", i + 1, result.Length);
            result[i] = $"{prefix}_第{i + 1:D3}页.pptx";
            Build([(deck, new[] { deck.Slides[i] })], Path.Combine(stage, result[i]));
        }
        return result;
    }

    private static void Build(List<(Deck Deck, string[] Slides)> selected, string destination)
    {
        string temp = Path.Combine(Path.GetDirectoryName(destination)!, ".ppt-" + Guid.NewGuid().ToString("N") + ".pptx");
        try
        {
            using (var output = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                var graph = new Writer(output, selected[0].Deck);
                foreach (var (deck, slides) in selected) graph.Import(deck, slides);
                graph.Finish();
            }
            using (var check = new Deck(temp))
                if (check.Slides.Length != selected.Sum(s => s.Slides.Length))
                    throw new InvalidDataException("演示文稿输出页数核对失败。");
            File.Move(temp, destination, false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private sealed class Writer
    {
        private readonly ZipArchive output;
        private readonly Deck first;
        private readonly XElement manifest = new(Types + "Types",
            new XElement(Types + "Default", new XAttribute("Extension","rels"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")));
        private readonly XElement presLinks = new(Rel + "Relationships");
        private readonly XElement masters = new(P + "sldMasterIdLst"), slides = new(P + "sldIdLst"), notes = new(P + "notesMasterIdLst");
        private readonly Dictionary<string, int> counters = new(StringComparer.OrdinalIgnoreCase);
        private uint masterId = 2147483648, slideId = 256;
        private int rid;
        private string? notesMaster;
        private long totalSize;
        private int entryCount;
        internal Writer(ZipArchive output, Deck first)
        {
            this.output = output;
            this.first = first;
            Register(Main, first.Type(Main));
        }

        private void Register(string name, string type) =>
            manifest.Add(new XElement(Types + "Override", new XAttribute("PartName", "/" + name), new XAttribute("ContentType", type)));
        private string Link(string type, string target)
        {
            string id = "rId" + (++rid);
            presLinks.Add(new XElement(Rel + "Relationship", new XAttribute("Id",id),
                new XAttribute("Type", R.NamespaceName + "/" + type), new XAttribute("Target",Relative(Main,target))));
            return id;
        }

        internal void Import(Deck deck, string[] selection)
        {
            if (deck.Presentation.Element(P + "embeddedFontLst") != null ||
                deck.Zip.Entries.Any(e => e.FullName.StartsWith("ppt/comments/") || e.FullName.StartsWith("ppt/threadedComments/")))
                throw new InvalidDataException("含嵌入字体或批注，请先另存普通副本，避免拆并时丢失关联。");
            var names = new Dictionary<string,string> { [Main] = Main };
            var todo = new Queue<string>();
            string Schedule(string old)
            {
                if (names.TryGetValue(old, out var known)) return known;
                if (old.StartsWith("ppt/slides/",StringComparison.Ordinal) && !selection.Contains(old))
                    throw new InvalidDataException("该页包含指向其他幻灯片的链接，拆分将导致引用失效。");
                if (old.StartsWith("ppt/notesMasters/") && old.EndsWith(".xml") && notesMaster != null)
                    return names[old] = notesMaster;
                string extension = Path.GetExtension(old);
                string stem = Regex.Replace(old[..^extension.Length], @"\d+$", "");
                string key = stem + "|" + extension;
                int n = counters[key] = counters.GetValueOrDefault(key) + 1;
                var name = stem + n + extension;
                names[old] = name;
                todo.Enqueue(old);
                Register(name, deck.Type(old));
                if (old.StartsWith("ppt/slideMasters/") && old.EndsWith(".xml"))
                    masters.Add(new XElement(P + "sldMasterId", new XAttribute("id",masterId++), new XAttribute(R + "id",Link("slideMaster",name))));
                if (old.StartsWith("ppt/notesMasters/") && old.EndsWith(".xml"))
                {
                    notesMaster = name;
                    notes.Add(new XElement(P + "notesMasterId", new XAttribute(R + "id",Link("notesMaster",name))));
                }
                return name;
            }
            foreach (string old in selection)
            {
                var name = Schedule(old);
                slides.Add(new XElement(P + "sldId", new XAttribute("id",slideId++), new XAttribute(R + "id",Link("slide",name))));
            }
            foreach (var rel in deck.Links.Elements())
            {
                string type = Require(rel,"Type").Split('/').Last();
                if (type is not ("theme" or "tableStyles")) continue;
                var old = Resolve(Main,Require(rel,"Target"));
                if (deck == first) Link(type,Schedule(old));
                else if (type == "tableStyles" && Notifications.ReadXml(deck.Entry(old)).Root!.Elements().Any())
                    throw new InvalidDataException("后续文稿含自定义表格样式，无法保证合并后外观。");
            }
            while (todo.TryDequeue(out var old))
            {
                string name = names[old];
                var entry = deck.Entry(old);
                if ((totalSize += entry.Length) > 256L * 1024 * 1024 || ++entryCount > 4096)
                    throw new InvalidDataException("演示文稿过大，请尝试分批合并。");
                if (old.StartsWith("ppt/slideMasters/") && old.EndsWith(".xml"))
                {
                    var master = Notifications.ReadXml(entry).Root!;
                    foreach (var layout in master.Descendants(P + "sldLayoutId")) layout.SetAttributeValue("id",masterId++);
                    Write(output, name, master);
                }
                else Copy(entry,output,name);
                if (deck.Zip.GetEntry(RelPath(old)) is not { } source) continue;
                var links = Notifications.ReadXml(source).Root!;
                foreach (var rel in links.Elements())
                {
                    if ((string?)rel.Attribute("TargetMode") == "External") continue;
                    string newTarget = Schedule(Resolve(old,Require(rel,"Target")));
                    rel.SetAttributeValue("Target",Relative(name, newTarget));
                }
                Write(output,RelPath(name),links);
            }
        }

        internal void Finish()
        {
            if (!masters.HasElements) throw new InvalidDataException("无法确认幻灯片母版，请先修复源文稿。");
            var original = first.Presentation;
            var main = new XElement(P + "presentation",
                original.Attributes().Where(a => a.IsNamespaceDeclaration),
                masters, notes.HasElements ? notes : null, slides,
                original.Element(P + "sldSz"), original.Element(P + "notesSz") ??
                    new XElement(P + "notesSz",new XAttribute("cx",6858000),new XAttribute("cy",9144000)),
                original.Element(P + "defaultTextStyle"));
            Write(output,Main,main);
            Write(output,RelPath(Main),presLinks);
            Write(output,Manifest,manifest);
            Write(output,"_rels/.rels",new XElement(Rel + "Relationships",
                new XElement(Rel + "Relationship",new XAttribute("Id","rId1"),
                    new XAttribute("Type",R.NamespaceName + "/officeDocument"),new XAttribute("Target",Main))));
        }
    }

    internal static int Font(string path, string destination, string font)
    {
        using var deck = new Deck(path);
        int changed = 0;
        string tmp = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using (var output = ZipFile.Open(tmp, ZipArchiveMode.Create))
                foreach (var e in deck.Zip.Entries)
                {
                    if (!e.FullName.StartsWith("ppt/") || !e.FullName.EndsWith(".xml"))
                    {
                        Copy(e, output, e.FullName);
                        continue;
                    }
                    var xml = Notifications.ReadXml(e).Root!;
                    foreach (var run in xml.Descendants().Where(x => x.Name == A + "r" || x.Name == A + "fld").ToArray())
                        if (run.Element(A + "rPr") == null) run.AddFirst(new XElement(A + "rPr"));
                    foreach (var props in xml.Descendants().Where(x => x.Name.Namespace == A &&
                        x.Name.LocalName is "rPr" or "defRPr" or "endParaRPr").ToArray())
                    {
                        props.Elements().Where(x => x.Name.Namespace == A && x.Name.LocalName is "latin" or "ea" or "cs").Remove();
                        var fonts = new[] {"latin","ea","cs"}.Select(tag => new XElement(A + tag, new XAttribute("typeface",font)));
                        var after = props.Elements().FirstOrDefault(x => x.Name.LocalName is "sym" or "hlinkClick" or "hlinkMouseOver" or "rtl" or "extLst");
                        if (after == null) props.Add(fonts); else after.AddBeforeSelf(fonts);
                        changed++;
                    }
                    foreach (var face in xml.Descendants().Where(x => x.Name.Namespace == A && x.Name.LocalName is "majorFont" or "minorFont")
                        .Elements().Where(x => x.Name.LocalName is "latin" or "ea" or "cs" || (string?)x.Attribute("script") is "Hans" or "Hant"))
                        face.SetAttributeValue("typeface",font);
                    Write(output,e.FullName,xml);
                }
            if (changed == 0) throw new InvalidDataException("未找到可编辑的文字或字体样式。");
            File.Move(tmp,destination,false);
            return changed;
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
