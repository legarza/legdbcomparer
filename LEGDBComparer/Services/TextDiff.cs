using System;
using System.Collections.Generic;

namespace LEGDBComparer.Services;

public enum DiffKind { Same, Added, Removed }

/// <summary>Line of a unified diff. Added = only in Source, Removed = only in Target.</summary>
public sealed record DiffLine(DiffKind Kind, string Text)
{
    public string Prefix => Kind switch { DiffKind.Added => "+ ", DiffKind.Removed => "- ", _ => "  " };
    public string Display => Prefix + Text;
    public string KindName => Kind.ToString();
}

/// <summary>One row of a side-by-side diff. Left = Source, Right = Target.</summary>
public sealed record SideBySideRow(int? LeftNo, string LeftText, string LeftKind, int? RightNo, string RightText, string RightKind)
{
    public string LeftNoText => LeftNo?.ToString() ?? "";
    public string RightNoText => RightNo?.ToString() ?? "";
}

public static class TextDiff
{
    /// <summary>Pairs unified diff lines into side-by-side rows (Source left, Target right).</summary>
    public static List<SideBySideRow> ToSideBySide(IReadOnlyList<DiffLine> lines)
    {
        var rows = new List<SideBySideRow>();
        int l = 0, r = 0, i = 0;
        while (i < lines.Count)
        {
            if (lines[i].Kind == DiffKind.Same)
            {
                rows.Add(new SideBySideRow(++l, lines[i].Text, "Same", ++r, lines[i].Text, "Same"));
                i++;
                continue;
            }
            var target = new List<string>();   // Removed = only in Target
            var source = new List<string>();   // Added   = only in Source
            while (i < lines.Count && lines[i].Kind != DiffKind.Same)
            {
                if (lines[i].Kind == DiffKind.Removed) target.Add(lines[i].Text); else source.Add(lines[i].Text);
                i++;
            }
            for (var k = 0; k < Math.Max(source.Count, target.Count); k++)
            {
                var hasL = k < source.Count; var hasR = k < target.Count;
                rows.Add(new SideBySideRow(
                    hasL ? ++l : null, hasL ? source[k] : "", hasL ? (hasR ? "Changed" : "Added") : "Empty",
                    hasR ? ++r : null, hasR ? target[k] : "", hasR ? (hasL ? "Changed" : "Removed") : "Empty"));
            }
        }
        return rows;
    }

    /// <summary>Line diff from target (old) to source (new).</summary>
    public static List<DiffLine> Compute(string? source, string? target)
    {
        var a = Lines(target);   // old
        var b = Lines(source);   // new
        var result = new List<DiffLine>();

        // trim common prefix/suffix to shrink the LCS table
        int start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        int endA = a.Length, endB = b.Length;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB--; }

        for (var i = 0; i < start; i++) result.Add(new DiffLine(DiffKind.Same, a[i]));

        var n = endA - start; var m = endB - start;
        if ((long)n * m > 16_000_000)
        {
            for (var i = start; i < endA; i++) result.Add(new DiffLine(DiffKind.Removed, a[i]));
            for (var j = start; j < endB; j++) result.Add(new DiffLine(DiffKind.Added, b[j]));
        }
        else
        {
            var lcs = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    lcs[i, j] = a[start + i] == b[start + j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            int x = 0, y = 0;
            while (x < n && y < m)
            {
                if (a[start + x] == b[start + y]) { result.Add(new DiffLine(DiffKind.Same, a[start + x])); x++; y++; }
                else if (lcs[x + 1, y] >= lcs[x, y + 1]) result.Add(new DiffLine(DiffKind.Removed, a[start + x++]));
                else result.Add(new DiffLine(DiffKind.Added, b[start + y++]));
            }
            while (x < n) result.Add(new DiffLine(DiffKind.Removed, a[start + x++]));
            while (y < m) result.Add(new DiffLine(DiffKind.Added, b[start + y++]));
        }

        for (var i = endA; i < a.Length; i++) result.Add(new DiffLine(DiffKind.Same, a[i]));
        return result;
    }

    private static string[] Lines(string? s) =>
        string.IsNullOrEmpty(s) ? Array.Empty<string>()
            : s.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd().Split('\n');
}
