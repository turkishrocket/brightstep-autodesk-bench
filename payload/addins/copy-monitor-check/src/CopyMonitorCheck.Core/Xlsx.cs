using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace CopyMonitorCheck.Core
{
    /// <summary>
    /// A small multi-sheet .xlsx writer (inline strings, bold header row, frozen top row). No third-party library, so nothing can clash
    /// with another add-in's DocumentFormat.OpenXml in the same Revit session (pattern of room-finishes XlsxWriter, copied, not shared).
    /// </summary>
    public static class Xlsx
    {
        public sealed class Sheet
        {
            public string Name { get; set; } = "";
            /// <summary>Lines above the table (plain text, column A).</summary>
            public List<string> Above { get; } = new List<string>();
            public IList<string> Header { get; set; } = new string[0];
            public List<string[]> Rows { get; } = new List<string[]>();
        }

        public static void WriteFile(string path, IList<Sheet> sheets)
        {
            var tmp = path + ".tmp";
            using (var fs = File.Create(tmp)) Write(fs, sheets);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        public static void Write(Stream output, IList<Sheet> sheets)
        {
            using var zip = new ZipArchive(output, ZipArchiveMode.Create, true);
            var ct = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
                + "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            var wb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
            var rels = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (int i = 0; i < sheets.Count; i++)
            {
                int n = i + 1;
                ct.Append("<Override PartName=\"/xl/worksheets/sheet" + n + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
                wb.Append("<sheet name=\"" + Xml(SafeName(sheets[i].Name)) + "\" sheetId=\"" + n + "\" r:id=\"rId" + n + "\"/>");
                rels.Append("<Relationship Id=\"rId" + n + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet" + n + ".xml\"/>");
                Entry(zip, "xl/worksheets/sheet" + n + ".xml", SheetXml(sheets[i]));
            }
            int sid = sheets.Count + 1;
            rels.Append("<Relationship Id=\"rId" + sid + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
            Entry(zip, "[Content_Types].xml", ct.Append("</Types>").ToString());
            Entry(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Entry(zip, "xl/workbook.xml", wb.Append("</sheets></workbook>").ToString());
            Entry(zip, "xl/_rels/workbook.xml.rels", rels.ToString());
            Entry(zip, "xl/styles.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
                + "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>"
                + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
                + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
                + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                + "<cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/></cellXfs>"
                + "</styleSheet>");
        }

        static string SheetXml(Sheet s)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            int headerRow = s.Above.Count + (s.Above.Count > 0 ? 2 : 1);
            if (s.Header.Count > 0)
                sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"" + headerRow + "\" topLeftCell=\"A" + (headerRow + 1) + "\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
            sb.Append("<sheetData>");
            int r = 1;
            foreach (var line in s.Above) Row(sb, r++, new[] { line }, false);
            if (s.Above.Count > 0) r++;
            if (s.Header.Count > 0) Row(sb, r++, s.Header, true);
            foreach (var row in s.Rows) Row(sb, r++, row, false);
            sb.Append("</sheetData></worksheet>");
            return sb.ToString();
        }

        static void Row(StringBuilder sb, int r, IList<string> cells, bool bold)
        {
            sb.Append("<row r=\"" + r + "\">");
            for (int c = 0; c < cells.Count; c++)
            {
                var v = cells[c] ?? "";
                if (v.Length == 0) continue;
                sb.Append("<c r=\"" + Column(c) + r + "\" t=\"inlineStr\"" + (bold ? " s=\"1\"" : "") + "><is><t xml:space=\"preserve\">" + Xml(v) + "</t></is></c>");
            }
            sb.Append("</row>");
        }

        public static string Column(int index)
        {
            var s = ""; index++;
            while (index > 0) { int m = (index - 1) % 26; s = (char)('A' + m) + s; index = (index - 1) / 26; }
            return s;
        }

        public static string SafeName(string n)
        {
            foreach (var c in new[] { ':', '\\', '/', '?', '*', '[', ']' }) n = n.Replace(c, ' ');
            return n.Length > 31 ? n.Substring(0, 31) : n;
        }

        static string Xml(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in s)
            {
                if (ch == '&') sb.Append("&amp;"); else if (ch == '<') sb.Append("&lt;"); else if (ch == '>') sb.Append("&gt;"); else if (ch == '"') sb.Append("&quot;");
                else if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r') sb.Append(' ');
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        static void Entry(ZipArchive zip, string name, string text)
        {
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(text);
        }
    }
}
