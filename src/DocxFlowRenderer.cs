using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

namespace PassSec
{
    public static class DocxFlowRenderer
    {
        private static readonly Dictionary<string, FontFamily> FontCache = new Dictionary<string, FontFamily>(StringComparer.OrdinalIgnoreCase);

        private static FontFamily GetCachedFontFamily(string fontName)
        {
            string key = string.IsNullOrEmpty(fontName) ? "Calibri" : fontName;
            FontFamily cached;
            if (FontCache.TryGetValue(key, out cached))
                return cached;
            var ff = new FontFamily(key + ", Segoe UI");
            FontCache[key] = ff;
            return ff;
        }

        private sealed class DocxStyleDef
        {
            public string StyleId;
            public string BasedOn;
            public string FontFamily;
            public double? FontSizeDip;
            public bool? Bold;
            public bool? Italic;
            public bool? Underline;
            public string ColorHex;
            public TextAlignment? Alignment;
            public double? SpaceBeforeDip;
            public double? SpaceAfterDip;
            public double? LeftIndentDip;
            public double? FirstLineDip;
            public List<double> TabStopsDip = new List<double>();
        }

        private sealed class RunStyleState
        {
            public string FontFamily = "Calibri";
            public double FontSizeDip = 14.67; // 11pt default Word font
            public bool Bold;
            public bool Italic;
            public bool Underline;
            public bool Strike;
            public Brush Foreground;
            public Brush Highlight;

            public RunStyleState Clone()
            {
                return (RunStyleState)MemberwiseClone();
            }
        }

        private static double TwipsToDip(double twips)
        {
            return twips / 15.0; // 1440 twips = 1 inch = 96 DIPs -> 15 twips per DIP
        }

        private static double HalfPointsToDip(double halfPts)
        {
            return (halfPts * 0.5) * (96.0 / 72.0);
        }

        public static FlowDocument RenderPlainText(string text, bool darkPaper, int tabSize, bool wrapLines, string searchQuery)
        {
            var doc = new FlowDocument();
            doc.PagePadding = new Thickness(24, 20, 24, 24);
            doc.Background = darkPaper
                ? new SolidColorBrush(Color.FromRgb(13, 18, 29))
                : Brushes.White;
            doc.Foreground = darkPaper
                ? new SolidColorBrush(Color.FromRgb(236, 242, 250))
                : new SolidColorBrush(Color.FromRgb(15, 23, 42));
            doc.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            doc.FontSize = 13.5;
            doc.PageWidth = wrapLines ? double.NaN : 2400;

            if (string.IsNullOrEmpty(text))
            {
                doc.Blocks.Add(new Paragraph(new Run("(Tệp trống)")) { Foreground = Brushes.Gray });
                return doc;
            }

            // Expand '\t' deterministically to exact column positions (like Notepad)
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var p = new Paragraph { Margin = new Thickness(0), LineHeight = 21 };
            var sbBlock = new StringBuilder();

            for (int i = 0; i < lines.Length; i++)
            {
                string expanded = ExpandTabsInLine(lines[i], tabSize);
                sbBlock.Append(expanded);
                if (i < lines.Length - 1)
                    sbBlock.Append('\n');
            }

            AppendTextWithHighlight(p.Inlines, sbBlock.ToString(), null, searchQuery, darkPaper);
            doc.Blocks.Add(p);
            return doc;
        }

        private static string ExpandTabsInLine(string line, int tabSize)
        {
            if (string.IsNullOrEmpty(line) || line.IndexOf('\t') < 0)
                return line;

            if (tabSize < 2) tabSize = 8;
            var sb = new StringBuilder(line.Length + 16);
            int col = 0;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\t')
                {
                    int spaces = tabSize - (col % tabSize);
                    sb.Append(' ', spaces);
                    col += spaces;
                }
                else
                {
                    sb.Append(c);
                    col++;
                }
            }
            return sb.ToString();
        }

        public static FlowDocument RenderImageBytes(byte[] imgBytes, bool darkPaper)
        {
            var doc = new FlowDocument();
            doc.PagePadding = new Thickness(24);
            doc.Background = darkPaper
                ? new SolidColorBrush(Color.FromRgb(13, 18, 29))
                : Brushes.White;

            try
            {
                var bi = new BitmapImage();
                using (var ms = new MemoryStream(imgBytes, false))
                {
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = ms;
                    bi.EndInit();
                    bi.Freeze();
                }

                var img = new Image
                {
                    Source = bi,
                    MaxWidth = 760,
                    Stretch = Stretch.Uniform,
                    Margin = new Thickness(0, 4, 0, 4)
                };
                doc.Blocks.Add(new BlockUIContainer(img));
            }
            catch
            {
                doc.Blocks.Add(new Paragraph(new Run("[Không thể đọc định dạng ảnh này.]")));
            }
            return doc;
        }

        public static FlowDocument RenderDocxBytes(byte[] docxBytes, bool darkPaper, string searchQuery)
        {
            var doc = new FlowDocument();
            doc.Background = darkPaper
                ? new SolidColorBrush(Color.FromRgb(15, 21, 34))
                : Brushes.White;
            doc.Foreground = darkPaper
                ? new SolidColorBrush(Color.FromRgb(236, 242, 250))
                : new SolidColorBrush(Color.FromRgb(17, 24, 39));
            doc.PagePadding = new Thickness(44, 36, 44, 40);
            doc.MaxPageWidth = 1120;
            doc.ColumnWidth = 99999; // Single continuous Word page column!

            try
            {
                using (var ms = new MemoryStream(docxBytes, false))
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Read, false, Encoding.UTF8))
                {
                    double defaultTabDip = ReadDefaultTabStopDip(zip);
                    string defaultFont;
                    double defaultSizeDip;
                    Dictionary<string, DocxStyleDef> styles = ReadStyles(zip, out defaultFont, out defaultSizeDip);
                    Dictionary<string, string> rels = ReadDocumentRels(zip);

                    doc.FontFamily = new FontFamily(defaultFont + ", Segoe UI");
                    doc.FontSize = defaultSizeDip;

                    ZipArchiveEntry docEntry = zip.GetEntry("word/document.xml");
                    if (docEntry == null)
                    {
                        doc.Blocks.Add(new Paragraph(new Run("[Tệp .docx không chứa phần thân văn bản chuẩn.]")));
                        return doc;
                    }

                    var xmlDoc = new XmlDocument();
                    xmlDoc.XmlResolver = null;
                    using (var s = docEntry.Open())
                    using (var xr = XmlReader.Create(s, CreateSafeXmlSettings()))
                    {
                        xmlDoc.Load(xr);
                    }

                    XmlNode body = FindChildLocal(xmlDoc.DocumentElement, "body");
                    if (body != null)
                    {
                        AppendBodyBlocks(body, doc.Blocks, styles, rels, zip, defaultFont, defaultSizeDip, defaultTabDip, darkPaper, searchQuery);
                    }

                    if (doc.Blocks.Count == 0)
                        doc.Blocks.Add(new Paragraph(new Run("(Tài liệu trống)")) { Foreground = Brushes.Gray });
                }
            }
            catch (Exception ex)
            {
                doc.Blocks.Add(new Paragraph(new Run("[Không thể hiển thị trực tiếp tệp .docx này: " + ex.Message + "]")));
            }

            return doc;
        }

        private static void AppendBodyBlocks(
            XmlNode container,
            BlockCollection blocks,
            Dictionary<string, DocxStyleDef> styles,
            Dictionary<string, string> rels,
            ZipArchive zip,
            string defaultFont,
            double defaultSizeDip,
            double defaultTabDip,
            bool darkPaper,
            string searchQuery)
        {
            foreach (XmlNode child in container.ChildNodes)
            {
                if (child.NodeType != XmlNodeType.Element) continue;
                if (child.LocalName == "p")
                {
                    blocks.Add(BuildParagraph(child, styles, rels, zip, defaultFont, defaultSizeDip, defaultTabDip, darkPaper, searchQuery));
                }
                else if (child.LocalName == "tbl")
                {
                    blocks.Add(BuildTable(child, styles, rels, zip, defaultFont, defaultSizeDip, defaultTabDip, darkPaper, searchQuery));
                }
                else if (child.LocalName == "sdt")
                {
                    XmlNode content = FindChildLocal(child, "sdtContent");
                    if (content != null)
                        AppendBodyBlocks(content, blocks, styles, rels, zip, defaultFont, defaultSizeDip, defaultTabDip, darkPaper, searchQuery);
                }
            }
        }

        private static XmlReaderSettings CreateSafeXmlSettings()
        {
            return new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreWhitespace = false
            };
        }

        private static double ReadDefaultTabStopDip(ZipArchive zip)
        {
            try
            {
                ZipArchiveEntry entry = zip.GetEntry("word/settings.xml");
                if (entry == null) return 48.0; // 720 twips = 48 DIPs
                using (var s = entry.Open())
                using (var xr = XmlReader.Create(s, CreateSafeXmlSettings()))
                {
                    while (xr.Read())
                    {
                        if (xr.NodeType == XmlNodeType.Element && xr.LocalName == "defaultTabStop")
                        {
                            string val = GetAttrLocal(xr, "val");
                            double twips;
                            if (double.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out twips) && twips > 60)
                                return TwipsToDip(twips);
                        }
                    }
                }
            }
            catch { }
            return 48.0;
        }

        private static Dictionary<string, string> ReadDocumentRels(ZipArchive zip)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                ZipArchiveEntry entry = zip.GetEntry("word/_rels/document.xml.rels");
                if (entry == null) return map;
                using (var s = entry.Open())
                using (var xr = XmlReader.Create(s, CreateSafeXmlSettings()))
                {
                    while (xr.Read())
                    {
                        if (xr.NodeType == XmlNodeType.Element && xr.LocalName == "Relationship")
                        {
                            string id = xr.GetAttribute("Id");
                            string target = xr.GetAttribute("Target");
                            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                                map[id] = target;
                        }
                    }
                }
            }
            catch { }
            return map;
        }

        private static Dictionary<string, DocxStyleDef> ReadStyles(ZipArchive zip, out string defaultFont, out double defaultSizeDip)
        {
            defaultFont = "Calibri";
            defaultSizeDip = 14.67; // 11pt
            var dict = new Dictionary<string, DocxStyleDef>(StringComparer.OrdinalIgnoreCase);

            try
            {
                ZipArchiveEntry entry = zip.GetEntry("word/styles.xml");
                if (entry == null) return dict;

                var xdoc = new XmlDocument();
                xdoc.XmlResolver = null;
                using (var s = entry.Open())
                using (var xr = XmlReader.Create(s, CreateSafeXmlSettings()))
                {
                    xdoc.Load(xr);
                }

                if (xdoc.DocumentElement == null) return dict;

                // Read docDefaults
                XmlNode docDefaults = FindChildLocal(xdoc.DocumentElement, "docDefaults");
                if (docDefaults != null)
                {
                    XmlNode rPrDef = FindChildLocal(docDefaults, "rPrDefault");
                    if (rPrDef != null)
                    {
                        XmlNode rPr = FindChildLocal(rPrDef, "rPr");
                        if (rPr != null)
                        {
                            string f = ParseFontName(rPr);
                            if (!string.IsNullOrEmpty(f)) defaultFont = f;
                            double? sz = ParseFontSizeDip(rPr);
                            if (sz.HasValue) defaultSizeDip = sz.Value;
                        }
                    }
                }

                foreach (XmlNode node in xdoc.DocumentElement.ChildNodes)
                {
                    if (node.NodeType != XmlNodeType.Element || node.LocalName != "style") continue;
                    string styleId = GetNodeAttrLocal(node, "styleId");
                    if (string.IsNullOrEmpty(styleId)) continue;

                    var def = new DocxStyleDef { StyleId = styleId };
                    XmlNode basedOn = FindChildLocal(node, "basedOn");
                    if (basedOn != null) def.BasedOn = GetNodeAttrLocal(basedOn, "val");

                    XmlNode pPr = FindChildLocal(node, "pPr");
                    if (pPr != null)
                    {
                        def.Alignment = ParseAlignment(pPr);
                        ParseSpacing(pPr, out def.SpaceBeforeDip, out def.SpaceAfterDip);
                        ParseIndents(pPr, out def.LeftIndentDip, out def.FirstLineDip);
                        ParseTabStops(pPr, def.TabStopsDip);
                    }

                    XmlNode rPr = FindChildLocal(node, "rPr");
                    if (rPr != null)
                    {
                        def.FontFamily = ParseFontName(rPr);
                        def.FontSizeDip = ParseFontSizeDip(rPr);
                        if (FindChildLocal(rPr, "b") != null) def.Bold = IsToggleOn(FindChildLocal(rPr, "b"));
                        if (FindChildLocal(rPr, "i") != null) def.Italic = IsToggleOn(FindChildLocal(rPr, "i"));
                        if (FindChildLocal(rPr, "u") != null) def.Underline = true;
                        XmlNode col = FindChildLocal(rPr, "color");
                        if (col != null) def.ColorHex = GetNodeAttrLocal(col, "val");
                    }

                    dict[styleId] = def;
                }
            }
            catch { }

            return dict;
        }

        private static Paragraph BuildParagraph(
            XmlNode pNode,
            Dictionary<string, DocxStyleDef> styles,
            Dictionary<string, string> rels,
            ZipArchive zip,
            string docFont,
            double docSizeDip,
            double defaultTabDip,
            bool darkPaper,
            string searchQuery)
        {
            var para = new Paragraph();
            para.Margin = new Thickness(0, 0, 0, 6);

            var baseRunStyle = new RunStyleState
            {
                FontFamily = docFont,
                FontSizeDip = docSizeDip,
                Foreground = darkPaper
                    ? new SolidColorBrush(Color.FromRgb(236, 242, 250))
                    : new SolidColorBrush(Color.FromRgb(17, 24, 39))
            };

            double leftIndent = 0;
            double firstLineIndent = 0;
            var tabStops = new List<double>();
            bool isListItem = false;

            XmlNode pPr = FindChildLocal(pNode, "pPr");
            if (pPr != null)
            {
                XmlNode pStyleNode = FindChildLocal(pPr, "pStyle");
                if (pStyleNode != null)
                {
                    string styleId = GetNodeAttrLocal(pStyleNode, "val");
                    ApplyStyleChain(styleId, styles, para, baseRunStyle, ref leftIndent, ref firstLineIndent, tabStops, darkPaper, 0);
                }

                TextAlignment? align = ParseAlignment(pPr);
                if (align.HasValue) para.TextAlignment = align.Value;

                double? sb, sa;
                ParseSpacing(pPr, out sb, out sa);
                Thickness m = para.Margin;
                if (sb.HasValue) m.Top = sb.Value;
                if (sa.HasValue) m.Bottom = sa.Value;
                para.Margin = m;

                double? li, fl;
                ParseIndents(pPr, out li, out fl);
                if (li.HasValue) leftIndent = li.Value;
                if (fl.HasValue) firstLineIndent = fl.Value;

                ParseTabStops(pPr, tabStops);

                if (FindChildLocal(pPr, "numPr") != null)
                    isListItem = true;

                XmlNode shd = FindChildLocal(pPr, "shd");
                if (shd != null && !darkPaper)
                {
                    Brush bg = ParseHexBrush(GetNodeAttrLocal(shd, "fill"));
                    if (bg != null) para.Background = bg;
                }
            }

            tabStops.Sort();

            Thickness finalMargin = para.Margin;
            finalMargin.Left = Math.Max(0, leftIndent);
            para.Margin = finalMargin;
            if (Math.Abs(firstLineIndent) > 0.1)
                para.TextIndent = firstLineIndent;

            // Track exact horizontal X cursor (in DIPs from page content left edge) so <w:tab/> aligns vertically across all lines!
            double cursorX = Math.Max(0, leftIndent + firstLineIndent);

            if (isListItem)
            {
                if (para.Margin.Left < 18)
                    para.Margin = new Thickness(22, para.Margin.Top, para.Margin.Right, para.Margin.Bottom);
                string bullet = "•  ";
                var bulletRun = new Run(bullet) { FontWeight = FontWeights.Bold };
                para.Inlines.Add(bulletRun);
                cursorX = para.Margin.Left + MeasureRunWidth(bullet, baseRunStyle);
            }

            AppendParagraphChildren(pNode, para.Inlines, baseRunStyle, styles, rels, zip, tabStops, defaultTabDip, para.Margin.Left, ref cursorX, darkPaper, searchQuery);
            return para;
        }

        private static void AppendParagraphChildren(
            XmlNode container,
            InlineCollection inlines,
            RunStyleState baseRunStyle,
            Dictionary<string, DocxStyleDef> styles,
            Dictionary<string, string> rels,
            ZipArchive zip,
            List<double> tabStops,
            double defaultTabDip,
            double wrapLeftDip,
            ref double cursorX,
            bool darkPaper,
            string searchQuery)
        {
            foreach (XmlNode child in container.ChildNodes)
            {
                if (child.NodeType != XmlNodeType.Element) continue;
                string ln = child.LocalName;
                if (ln == "r")
                {
                    AppendWordRun(child, inlines, baseRunStyle, styles, rels, zip, tabStops, defaultTabDip, wrapLeftDip, ref cursorX, darkPaper, searchQuery);
                }
                else if (ln == "hyperlink" || ln == "ins" || ln == "smartTag" || ln == "fldSimple")
                {
                    AppendParagraphChildren(child, inlines, baseRunStyle, styles, rels, zip, tabStops, defaultTabDip, wrapLeftDip, ref cursorX, darkPaper, searchQuery);
                }
                else if (ln == "sdt")
                {
                    XmlNode sdtContent = FindChildLocal(child, "sdtContent");
                    if (sdtContent != null)
                        AppendParagraphChildren(sdtContent, inlines, baseRunStyle, styles, rels, zip, tabStops, defaultTabDip, wrapLeftDip, ref cursorX, darkPaper, searchQuery);
                }
            }
        }

        private static void AppendWordRun(
            XmlNode rNode,
            InlineCollection inlines,
            RunStyleState paraBaseStyle,
            Dictionary<string, DocxStyleDef> styles,
            Dictionary<string, string> rels,
            ZipArchive zip,
            List<double> customTabs,
            double defaultTabDip,
            double wrapLeftDip,
            ref double cursorX,
            bool darkPaper,
            string searchQuery)
        {
            RunStyleState style = paraBaseStyle.Clone();
            XmlNode rPr = FindChildLocal(rNode, "rPr");
            if (rPr != null)
            {
                XmlNode rStyleNode = FindChildLocal(rPr, "rStyle");
                if (rStyleNode != null)
                {
                    DocxStyleDef cDef;
                    string cid = GetNodeAttrLocal(rStyleNode, "val");
                    if (!string.IsNullOrEmpty(cid) && styles.TryGetValue(cid, out cDef))
                        ApplyStyleToRunState(cDef, style, darkPaper);
                }

                string fn = ParseFontName(rPr);
                if (!string.IsNullOrEmpty(fn)) style.FontFamily = fn;

                double? sz = ParseFontSizeDip(rPr);
                if (sz.HasValue) style.FontSizeDip = sz.Value;

                XmlNode bNode = FindChildLocal(rPr, "b");
                if (bNode != null) style.Bold = IsToggleOn(bNode);

                XmlNode iNode = FindChildLocal(rPr, "i");
                if (iNode != null) style.Italic = IsToggleOn(iNode);

                XmlNode uNode = FindChildLocal(rPr, "u");
                if (uNode != null)
                {
                    string uVal = GetNodeAttrLocal(uNode, "val");
                    style.Underline = !string.Equals(uVal, "none", StringComparison.OrdinalIgnoreCase);
                }

                if (FindChildLocal(rPr, "strike") != null)
                    style.Strike = IsToggleOn(FindChildLocal(rPr, "strike"));

                XmlNode colNode = FindChildLocal(rPr, "color");
                if (colNode != null)
                {
                    string hex = GetNodeAttrLocal(colNode, "val");
                    Brush customFg = ParseRunForeground(hex, darkPaper);
                    if (customFg != null) style.Foreground = customFg;
                }

                XmlNode hlNode = FindChildLocal(rPr, "highlight");
                if (hlNode != null)
                {
                    style.Highlight = ParseWordHighlightBrush(GetNodeAttrLocal(hlNode, "val"), darkPaper);
                }
                else
                {
                    XmlNode shdNode = FindChildLocal(rPr, "shd");
                    if (shdNode != null && !darkPaper)
                        style.Highlight = ParseHexBrush(GetNodeAttrLocal(shdNode, "fill"));
                }
            }

            foreach (XmlNode child in rNode.ChildNodes)
            {
                if (child.NodeType != XmlNodeType.Element) continue;
                string ln = child.LocalName;

                if (ln == "t")
                {
                    string txt = child.InnerText;
                    if (!string.IsNullOrEmpty(txt))
                    {
                        if (txt.IndexOf('\t') >= 0)
                        {
                            string[] segs = txt.Split('\t');
                            for (int sIdx = 0; sIdx < segs.Length; sIdx++)
                            {
                                if (segs[sIdx].Length > 0)
                                {
                                    AppendTextWithHighlight(inlines, segs[sIdx], style, searchQuery, darkPaper);
                                    cursorX += MeasureRunWidth(segs[sIdx], style);
                                }
                                if (sIdx < segs.Length - 1)
                                {
                                    InsertDocxTabSpacer(inlines, customTabs, defaultTabDip, ref cursorX);
                                }
                            }
                        }
                        else
                        {
                            AppendTextWithHighlight(inlines, txt, style, searchQuery, darkPaper);
                            cursorX += MeasureRunWidth(txt, style);
                        }
                    }
                }
                else if (ln == "tab")
                {
                    InsertDocxTabSpacer(inlines, customTabs, defaultTabDip, ref cursorX);
                }
                else if (ln == "br" || ln == "cr")
                {
                    inlines.Add(new LineBreak());
                    cursorX = wrapLeftDip;
                }
                else if (ln == "drawing" || ln == "pict")
                {
                    Image embeddedImg = TryExtractEmbeddedDrawing(child, rels, zip);
                    if (embeddedImg != null)
                    {
                        inlines.Add(new InlineUIContainer(embeddedImg));
                    }
                }
            }
        }

        private static void InsertDocxTabSpacer(InlineCollection inlines, List<double> customTabs, double defaultTabDip, ref double cursorX)
        {
            double nextX = ComputeNextTabStopDip(cursorX, customTabs, defaultTabDip);
            double deltaWidth = Math.Max(6.0, nextX - cursorX);
            var spacer = new Border
            {
                Width = deltaWidth,
                Height = 1,
                Background = Brushes.Transparent,
                Focusable = false,
                Tag = "DOCX_TAB"
            };
            inlines.Add(new InlineUIContainer(spacer) { BaselineAlignment = BaselineAlignment.Baseline });
            cursorX = nextX;
        }

        private static double ComputeNextTabStopDip(double currentX, List<double> customTabs, double defaultTabDip)
        {
            if (customTabs != null && customTabs.Count > 0)
            {
                for (int i = 0; i < customTabs.Count; i++)
                {
                    if (customTabs[i] > currentX + 1.5)
                        return customTabs[i];
                }
            }

            if (defaultTabDip < 12.0) defaultTabDip = 48.0;
            double stepIndex = Math.Floor((currentX + 1.5) / defaultTabDip) + 1.0;
            return stepIndex * defaultTabDip;
        }

        private static double MeasureRunWidth(string text, RunStyleState style)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var typeface = new Typeface(
                GetCachedFontFamily(style.FontFamily),
                style.Italic ? FontStyles.Italic : FontStyles.Normal,
                style.Bold ? FontWeights.Bold : FontWeights.Normal,
                FontStretches.Normal);

            #pragma warning disable 0618
            var ft = new FormattedText(
                text,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface,
                style.FontSizeDip,
                Brushes.Black);
            #pragma warning restore 0618

            return ft.WidthIncludingTrailingWhitespace;
        }

        private static Table BuildTable(
            XmlNode tblNode,
            Dictionary<string, DocxStyleDef> styles,
            Dictionary<string, string> rels,
            ZipArchive zip,
            string docFont,
            double docSizeDip,
            double defaultTabDip,
            bool darkPaper,
            string searchQuery)
        {
            var table = new Table();
            table.CellSpacing = 0;
            table.Margin = new Thickness(0, 6, 0, 10);

            Brush borderBrush = darkPaper
                ? new SolidColorBrush(Color.FromRgb(56, 72, 102))
                : new SolidColorBrush(Color.FromRgb(180, 192, 210));

            table.BorderBrush = borderBrush;
            table.BorderThickness = new Thickness(1, 1, 0, 0);

            // Column grid widths
            XmlNode tblGrid = FindChildLocal(tblNode, "tblGrid");
            if (tblGrid != null)
            {
                var widths = new List<double>();
                double totalW = 0;
                foreach (XmlNode gc in tblGrid.ChildNodes)
                {
                    if (gc.NodeType == XmlNodeType.Element && gc.LocalName == "gridCol")
                    {
                        double tw;
                        if (double.TryParse(GetNodeAttrLocal(gc, "w"), NumberStyles.Any, CultureInfo.InvariantCulture, out tw) && tw > 0)
                        {
                            double dip = TwipsToDip(tw);
                            widths.Add(dip);
                            totalW += dip;
                        }
                    }
                }

                for (int i = 0; i < widths.Count; i++)
                {
                    var col = new TableColumn();
                    if (totalW > 50)
                        col.Width = new GridLength(widths[i] / totalW, GridUnitType.Star);
                    table.Columns.Add(col);
                }
            }

            var rowGroup = new TableRowGroup();
            foreach (XmlNode trNode in tblNode.ChildNodes)
            {
                if (trNode.NodeType != XmlNodeType.Element || trNode.LocalName != "tr") continue;
                var row = new TableRow();

                foreach (XmlNode tcNode in trNode.ChildNodes)
                {
                    if (tcNode.NodeType != XmlNodeType.Element || tcNode.LocalName != "tc") continue;
                    var cell = new TableCell
                    {
                        BorderBrush = borderBrush,
                        BorderThickness = new Thickness(0, 0, 1, 1),
                        Padding = new Thickness(8, 5, 8, 5)
                    };

                    XmlNode tcPr = FindChildLocal(tcNode, "tcPr");
                    if (tcPr != null)
                    {
                        XmlNode spanNode = FindChildLocal(tcPr, "gridSpan");
                        if (spanNode != null)
                        {
                            int span;
                            if (int.TryParse(GetNodeAttrLocal(spanNode, "val"), out span) && span > 1)
                                cell.ColumnSpan = span;
                        }

                        XmlNode shdNode = FindChildLocal(tcPr, "shd");
                        if (shdNode != null)
                        {
                            Brush cellBg = ParseCellBackground(GetNodeAttrLocal(shdNode, "fill"), darkPaper);
                            if (cellBg != null) cell.Background = cellBg;
                        }
                    }

                    bool addedBlock = false;
                    foreach (XmlNode cellChild in tcNode.ChildNodes)
                    {
                        if (cellChild.NodeType != XmlNodeType.Element) continue;
                        if (cellChild.LocalName == "p")
                        {
                            Paragraph cp = BuildParagraph(cellChild, styles, rels, zip, docFont, docSizeDip, defaultTabDip, darkPaper, searchQuery);
                            cp.Margin = new Thickness(cp.Margin.Left, 1, 0, 2);
                            cell.Blocks.Add(cp);
                            addedBlock = true;
                        }
                        else if (cellChild.LocalName == "tbl")
                        {
                            cell.Blocks.Add(BuildTable(cellChild, styles, rels, zip, docFont, docSizeDip, defaultTabDip, darkPaper, searchQuery));
                            addedBlock = true;
                        }
                    }

                    if (!addedBlock)
                        cell.Blocks.Add(new Paragraph { Margin = new Thickness(0) });

                    row.Cells.Add(cell);
                }

                if (row.Cells.Count > 0)
                    rowGroup.Rows.Add(row);
            }

            table.RowGroups.Add(rowGroup);
            return table;
        }

        private static Image TryExtractEmbeddedDrawing(XmlNode drawingNode, Dictionary<string, string> rels, ZipArchive zip)
        {
            try
            {
                string embedId = FindDeepAttributeLocal(drawingNode, "embed") ?? FindDeepAttributeLocal(drawingNode, "id");
                if (string.IsNullOrEmpty(embedId)) return null;

                string relTarget;
                if (!rels.TryGetValue(embedId, out relTarget) || string.IsNullOrEmpty(relTarget))
                    return null;

                string entryPath = relTarget.StartsWith("/", StringComparison.Ordinal)
                    ? relTarget.TrimStart('/')
                    : "word/" + relTarget.TrimStart('.');
                entryPath = entryPath.Replace("word//", "word/");

                ZipArchiveEntry imgEntry = zip.GetEntry(entryPath);
                if (imgEntry == null) return null;

                byte[] bytes;
                using (var ms = new MemoryStream((int)imgEntry.Length))
                using (var s = imgEntry.Open())
                {
                    s.CopyTo(ms);
                    bytes = ms.ToArray();
                }

                var bi = new BitmapImage();
                using (var bms = new MemoryStream(bytes, false))
                {
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = bms;
                    bi.EndInit();
                    bi.Freeze();
                }
                Array.Clear(bytes, 0, bytes.Length);

                return new Image
                {
                    Source = bi,
                    MaxWidth = 640,
                    MaxHeight = 480,
                    Stretch = Stretch.Uniform,
                    Margin = new Thickness(0, 4, 0, 4)
                };
            }
            catch
            {
                return null;
            }
        }

        private static void AppendTextWithHighlight(
            InlineCollection inlines,
            string text,
            RunStyleState style,
            string query,
            bool darkPaper)
        {
            if (string.IsNullOrEmpty(query))
            {
                inlines.Add(CreateStyledRun(text, style, false));
                return;
            }

            int pos = 0;
            while (pos < text.Length)
            {
                int hit = text.IndexOf(query, pos, StringComparison.OrdinalIgnoreCase);
                if (hit < 0)
                {
                    inlines.Add(CreateStyledRun(text.Substring(pos), style, false));
                    break;
                }
                if (hit > pos)
                    inlines.Add(CreateStyledRun(text.Substring(pos, hit - pos), style, false));

                inlines.Add(CreateStyledRun(text.Substring(hit, query.Length), style, true));
                pos = hit + query.Length;
            }
        }

        private static Run CreateStyledRun(string text, RunStyleState style, bool isSearchHit)
        {
            var r = new Run(text);
            if (style != null)
            {
                r.FontFamily = GetCachedFontFamily(style.FontFamily);
                r.FontSize = style.FontSizeDip;
                if (style.Bold) r.FontWeight = FontWeights.Bold;
                if (style.Italic) r.FontStyle = FontStyles.Italic;

                if (style.Underline && style.Strike)
                {
                    var col = new TextDecorationCollection();
                    col.Add(TextDecorations.Underline);
                    col.Add(TextDecorations.Strikethrough);
                    r.TextDecorations = col;
                }
                else if (style.Underline)
                {
                    r.TextDecorations = TextDecorations.Underline;
                }
                else if (style.Strike)
                {
                    r.TextDecorations = TextDecorations.Strikethrough;
                }

                if (style.Foreground != null)
                    r.Foreground = style.Foreground;
                if (style.Highlight != null)
                    r.Background = style.Highlight;
            }

            if (isSearchHit)
            {
                r.Background = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                r.Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            }

            return r;
        }

        private static void ApplyStyleChain(
            string styleId,
            Dictionary<string, DocxStyleDef> styles,
            Paragraph para,
            RunStyleState runStyle,
            ref double leftIndent,
            ref double firstLine,
            List<double> tabStops,
            bool darkPaper,
            int depth)
        {
            if (string.IsNullOrEmpty(styleId) || depth > 8) return;
            DocxStyleDef def;
            if (!styles.TryGetValue(styleId, out def)) return;

            if (!string.IsNullOrEmpty(def.BasedOn))
                ApplyStyleChain(def.BasedOn, styles, para, runStyle, ref leftIndent, ref firstLine, tabStops, darkPaper, depth + 1);

            if (def.Alignment.HasValue) para.TextAlignment = def.Alignment.Value;
            Thickness m = para.Margin;
            if (def.SpaceBeforeDip.HasValue) m.Top = def.SpaceBeforeDip.Value;
            if (def.SpaceAfterDip.HasValue) m.Bottom = def.SpaceAfterDip.Value;
            para.Margin = m;

            if (def.LeftIndentDip.HasValue) leftIndent = def.LeftIndentDip.Value;
            if (def.FirstLineDip.HasValue) firstLine = def.FirstLineDip.Value;
            for (int i = 0; i < def.TabStopsDip.Count; i++)
                tabStops.Add(def.TabStopsDip[i]);

            ApplyStyleToRunState(def, runStyle, darkPaper);
        }

        private static void ApplyStyleToRunState(DocxStyleDef def, RunStyleState runStyle, bool darkPaper)
        {
            if (!string.IsNullOrEmpty(def.FontFamily)) runStyle.FontFamily = def.FontFamily;
            if (def.FontSizeDip.HasValue) runStyle.FontSizeDip = def.FontSizeDip.Value;
            if (def.Bold.HasValue) runStyle.Bold = def.Bold.Value;
            if (def.Italic.HasValue) runStyle.Italic = def.Italic.Value;
            if (def.Underline.HasValue) runStyle.Underline = def.Underline.Value;
            if (!string.IsNullOrEmpty(def.ColorHex))
            {
                Brush b = ParseRunForeground(def.ColorHex, darkPaper);
                if (b != null) runStyle.Foreground = b;
            }
        }

        private static string ParseFontName(XmlNode rPr)
        {
            XmlNode rf = FindChildLocal(rPr, "rFonts");
            if (rf == null) return null;
            string f = GetNodeAttrLocal(rf, "ascii");
            if (string.IsNullOrEmpty(f)) f = GetNodeAttrLocal(rf, "hAnsi");
            if (string.IsNullOrEmpty(f)) f = GetNodeAttrLocal(rf, "cs");
            return f;
        }

        private static double? ParseFontSizeDip(XmlNode rPr)
        {
            XmlNode sz = FindChildLocal(rPr, "sz");
            if (sz == null) return null;
            double hp;
            if (double.TryParse(GetNodeAttrLocal(sz, "val"), NumberStyles.Any, CultureInfo.InvariantCulture, out hp) && hp >= 8 && hp <= 200)
                return HalfPointsToDip(hp);
            return null;
        }

        private static TextAlignment? ParseAlignment(XmlNode pPr)
        {
            XmlNode jc = FindChildLocal(pPr, "jc");
            if (jc == null) return null;
            string v = (GetNodeAttrLocal(jc, "val") ?? "").ToLowerInvariant();
            if (v == "center") return TextAlignment.Center;
            if (v == "right" || v == "end") return TextAlignment.Right;
            if (v == "both" || v == "distribute") return TextAlignment.Justify;
            if (v == "left" || v == "start") return TextAlignment.Left;
            return null;
        }

        private static void ParseSpacing(XmlNode pPr, out double? beforeDip, out double? afterDip)
        {
            beforeDip = null;
            afterDip = null;
            XmlNode sp = FindChildLocal(pPr, "spacing");
            if (sp == null) return;
            double b, a;
            if (double.TryParse(GetNodeAttrLocal(sp, "before"), NumberStyles.Any, CultureInfo.InvariantCulture, out b))
                beforeDip = Math.Min(64, TwipsToDip(b));
            if (double.TryParse(GetNodeAttrLocal(sp, "after"), NumberStyles.Any, CultureInfo.InvariantCulture, out a))
                afterDip = Math.Min(64, TwipsToDip(a));
        }

        private static void ParseIndents(XmlNode pPr, out double? leftDip, out double? firstLineDip)
        {
            leftDip = null;
            firstLineDip = null;
            XmlNode ind = FindChildLocal(pPr, "ind");
            if (ind == null) return;

            string leftStr = GetNodeAttrLocal(ind, "left");
            if (string.IsNullOrEmpty(leftStr)) leftStr = GetNodeAttrLocal(ind, "start");
            double lv;
            if (double.TryParse(leftStr, NumberStyles.Any, CultureInfo.InvariantCulture, out lv))
                leftDip = TwipsToDip(lv);

            double fl;
            if (double.TryParse(GetNodeAttrLocal(ind, "firstLine"), NumberStyles.Any, CultureInfo.InvariantCulture, out fl))
                firstLineDip = TwipsToDip(fl);
            else if (double.TryParse(GetNodeAttrLocal(ind, "hanging"), NumberStyles.Any, CultureInfo.InvariantCulture, out fl))
                firstLineDip = -TwipsToDip(fl);
        }

        private static void ParseTabStops(XmlNode pPr, List<double> stops)
        {
            XmlNode tabs = FindChildLocal(pPr, "tabs");
            if (tabs == null) return;
            foreach (XmlNode t in tabs.ChildNodes)
            {
                if (t.NodeType != XmlNodeType.Element || t.LocalName != "tab") continue;
                string val = (GetNodeAttrLocal(t, "val") ?? "").ToLowerInvariant();
                double posTwips;
                if (!double.TryParse(GetNodeAttrLocal(t, "pos"), NumberStyles.Any, CultureInfo.InvariantCulture, out posTwips))
                    continue;
                double dip = TwipsToDip(posTwips);
                if (val == "clear")
                    stops.RemoveAll(x => Math.Abs(x - dip) < 1.0);
                else if (dip > 0)
                    stops.Add(dip);
            }
        }

        private static bool IsToggleOn(XmlNode node)
        {
            if (node == null) return false;
            string v = GetNodeAttrLocal(node, "val");
            if (string.IsNullOrEmpty(v)) return true;
            return !(v == "0" || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "off", StringComparison.OrdinalIgnoreCase));
        }

        private static Brush ParseRunForeground(string hex, bool darkPaper)
        {
            if (string.IsNullOrEmpty(hex) || string.Equals(hex, "auto", StringComparison.OrdinalIgnoreCase))
                return null;
            Color? c = ParseHexColor(hex);
            if (!c.HasValue) return null;
            Color col = c.Value;

            if (darkPaper)
            {
                // Lighten near-black text automatically when viewing on Dark Reading sheet
                double lum = 0.299 * col.R + 0.587 * col.G + 0.114 * col.B;
                if (lum < 65)
                    return new SolidColorBrush(Color.FromRgb(236, 242, 250));
            }
            return new SolidColorBrush(col);
        }

        private static Brush ParseCellBackground(string hex, bool darkPaper)
        {
            Color? c = ParseHexColor(hex);
            if (!c.HasValue) return null;
            if (darkPaper)
                return new SolidColorBrush(Color.FromArgb(45, c.Value.R, c.Value.G, c.Value.B));
            return new SolidColorBrush(c.Value);
        }

        private static Brush ParseHexBrush(string hex)
        {
            Color? c = ParseHexColor(hex);
            return c.HasValue ? new SolidColorBrush(c.Value) : null;
        }

        private static Color? ParseHexColor(string hex)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length != 6 || string.Equals(hex, "auto", StringComparison.OrdinalIgnoreCase))
                return null;
            byte r, g, b;
            if (byte.TryParse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) &&
                byte.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) &&
                byte.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
            {
                return Color.FromRgb(r, g, b);
            }
            return null;
        }

        private static Brush ParseWordHighlightBrush(string name, bool darkPaper)
        {
            if (string.IsNullOrEmpty(name) || name == "none") return null;
            byte alpha = darkPaper ? (byte)90 : (byte)200;
            switch (name.ToLowerInvariant())
            {
                case "yellow": return new SolidColorBrush(Color.FromArgb(alpha, 254, 240, 138));
                case "green": return new SolidColorBrush(Color.FromArgb(alpha, 134, 239, 172));
                case "cyan": return new SolidColorBrush(Color.FromArgb(alpha, 103, 232, 249));
                case "magenta": return new SolidColorBrush(Color.FromArgb(alpha, 240, 171, 252));
                case "red": return new SolidColorBrush(Color.FromArgb(alpha, 252, 165, 165));
                case "lightgray": return new SolidColorBrush(Color.FromArgb(alpha, 226, 232, 240));
                default: return new SolidColorBrush(Color.FromArgb(alpha, 253, 224, 71));
            }
        }

        private static XmlNode FindChildLocal(XmlNode parent, string localName)
        {
            if (parent == null) return null;
            foreach (XmlNode n in parent.ChildNodes)
            {
                if (n.NodeType == XmlNodeType.Element && n.LocalName == localName)
                    return n;
            }
            return null;
        }

        private static string GetNodeAttrLocal(XmlNode node, string attrLocalName)
        {
            if (node == null || node.Attributes == null) return null;
            foreach (XmlAttribute a in node.Attributes)
            {
                if (a.LocalName == attrLocalName)
                    return a.Value;
            }
            return null;
        }

        private static string GetAttrLocal(XmlReader xr, string attrLocalName)
        {
            if (!xr.HasAttributes) return null;
            for (int i = 0; i < xr.AttributeCount; i++)
            {
                xr.MoveToAttribute(i);
                if (xr.LocalName == attrLocalName)
                {
                    string v = xr.Value;
                    xr.MoveToElement();
                    return v;
                }
            }
            xr.MoveToElement();
            return null;
        }

        private static string FindDeepAttributeLocal(XmlNode node, string attrLocalName)
        {
            if (node == null) return null;
            string direct = GetNodeAttrLocal(node, attrLocalName);
            if (!string.IsNullOrEmpty(direct)) return direct;
            foreach (XmlNode child in node.ChildNodes)
            {
                string found = FindDeepAttributeLocal(child, attrLocalName);
                if (!string.IsNullOrEmpty(found)) return found;
            }
            return null;
        }
    }
}
