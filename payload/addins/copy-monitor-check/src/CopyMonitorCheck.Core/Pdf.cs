using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CopyMonitorCheck.Core
{
    /// <summary>
    /// The one-page PDF (SPEC story 4): Letter landscape, Helvetica (a standard PDF font, nothing embedded), the summary lines, then only
    /// the Changed and Check rows. A long list continues on more pages with the header row repeated.
    /// </summary>
    public static class Pdf
    {
        const double W = 792, H = 612, M = 30, Size = 7, Lead = 10;
        /// <summary>Column widths (points) for Status, Kind, Host element, Link file, Source, Reason.</summary>
        static readonly double[] Cols = { 40, 60, 110, 120, 100, 302 };
        static readonly string[] Heads = { "Status", "Kind", "Host element", "Link file", "Source", "Reason" };

        public static void WriteFile(string path, ReportInput i)
        {
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, Build(i));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Changed and Check rows only (OK rows are counted in the header).</summary>
        public static List<string[]> TableRows(ReportInput i) =>
            i.Result.Rows.Where(r => r.Status != Status.Ok).Select(r => new[] { Report.StatusWord(r), Report.KindWord(r), r.HostName, r.LinkFile, r.SourceName, r.Reason }).ToList();

        public static byte[] Build(ReportInput i)
        {
            var pages = new List<StringBuilder>();
            StringBuilder cur = null!; double y = 0;
            var rows = TableRows(i);
            void Page(bool head)
            {
                cur = new StringBuilder(); pages.Add(cur); y = H - M;
                if (head)
                {
                    var hl = Report.HeaderLines(i);
                    for (int k = 0; k < hl.Count; k++) { Text(cur, M, y, hl[k], k == 0, k == 0 ? 12 : 8, W - 2 * M); y -= k == 0 ? 16 : 11; }
                    Text(cur, M, y, Report.SinceLine(i), false, 8, W - 2 * M); y -= 11;
                    Text(cur, M, y, rows.Count == 0 ? "Every monitored element is OK." : "Changed and Check rows:", true, 8, W - 2 * M); y -= 14;
                    if (rows.Count == 0) return;
                }
                double x = M;
                for (int c = 0; c < Cols.Length; c++) { Text(cur, x, y, Heads[c], true, Size, Cols[c] - 3); x += Cols[c]; }
                y -= 3; cur.Append(F(M) + " " + F(y) + " m " + F(W - M) + " " + F(y) + " l S\n"); y -= Lead - 2;
            }
            Page(true);
            foreach (var row in rows)
            {
                if (y < M + Lead) Page(false);
                double x = M;
                for (int c = 0; c < Cols.Length; c++) { Text(cur, x, y, row[c], c == 0, Size, Cols[c] - 3); x += Cols[c]; }
                y -= Lead;
            }
            for (int p = 0; p < pages.Count; p++) Text(pages[p], W - M - 60, M / 2, "Page " + (p + 1) + " of " + pages.Count, false, 7, 60);
            return Assemble(pages);
        }

        static string F(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>Helvetica average width ~0.52 em; text cut with "..." to fit its column.</summary>
        public static string Fit(string s, double size, double width)
        {
            int max = Math.Max(1, (int)(width / (size * 0.52)));
            return s.Length <= max ? s : s.Substring(0, Math.Max(0, max - 3)) + "...";
        }

        static void Text(StringBuilder sb, double x, double y, string s, bool bold, double size, double width) =>
            sb.Append("BT /" + (bold ? "F2 " : "F1 ") + F(size) + " Tf " + F(x) + " " + F(y) + " Td (" + Escape(Fit(s ?? "", size, width)) + ") Tj ET\n");

        public static string Escape(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in s)
            {
                if (ch == '\\' || ch == '(' || ch == ')') sb.Append('\\').Append(ch);
                else if (ch < 32) sb.Append(' ');
                else if (ch > 255) sb.Append('?');
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        static byte[] Assemble(List<StringBuilder> pages)
        {
            var latin1 = Encoding.GetEncoding("ISO-8859-1");
            var objs = new List<string>();
            int n = pages.Count;
            // 1 catalog, 2 pages, 3 F1, 4 F2, then per page: page obj, content obj
            objs.Add("<< /Type /Catalog /Pages 2 0 R >>");
            objs.Add("<< /Type /Pages /Kids [" + string.Join(" ", Enumerable.Range(0, n).Select(k => (5 + 2 * k) + " 0 R")) + "] /Count " + n + " >>");
            objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
            objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
            foreach (var p in pages)
            {
                int me = 5 + objs.Count - 4;
                var content = "0.6 w\n" + p;
                objs.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + F(W) + " " + F(H) + "] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents " + (me + 1) + " 0 R >>");
                objs.Add("<< /Length " + latin1.GetByteCount(content) + " >>\nstream\n" + content + "\nendstream");
            }
            using var ms = new MemoryStream();
            void W8(string t) { var b = latin1.GetBytes(t); ms.Write(b, 0, b.Length); }
            W8("%PDF-1.4\n");
            var offs = new List<long>();
            for (int k = 0; k < objs.Count; k++) { offs.Add(ms.Position); W8((k + 1) + " 0 obj\n" + objs[k] + "\nendobj\n"); }
            long xref = ms.Position;
            W8("xref\n0 " + (objs.Count + 1) + "\n0000000000 65535 f \n");
            foreach (var o in offs) W8(o.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            W8("trailer\n<< /Size " + (objs.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
            return ms.ToArray();
        }
    }
}
