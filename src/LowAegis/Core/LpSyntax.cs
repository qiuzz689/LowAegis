using System;
using System.Collections.Generic;

namespace LowAegis.Core;

/// <summary>逻辑处理器区间语法: "2,3,4-7" 解析与格式化（UI 与测试共用）。</summary>
public static class LpSyntax
{
    public static int[] Parse(string text)
    {
        var list = new List<int>();
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<int>();
        foreach (var part in text.Split(new[] { ',', '，', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var p = part.Trim();
            if (p.Contains('-') || p.Contains('–'))
            {
                var r = p.Split(new[] { '-', '–' }, 2);
                if (int.TryParse(r[0].Trim(), out int a) && int.TryParse(r[1].Trim(), out int b) && a <= b)
                {
                    for (int i = a; i <= b && i < 256; i++) list.Add(i);
                }
            }
            else if (int.TryParse(p, out int n))
            {
                list.Add(n);
            }
        }
        return list.ToArray();
    }

    public static string Format(int[] lps)
    {
        if (lps == null || lps.Length == 0) return "";
        var sorted = new List<int>(lps);
        sorted.Sort();
        var parts = new List<string>();
        int i = 0;
        while (i < sorted.Count)
        {
            int start = sorted[i];
            while (i + 1 < sorted.Count && sorted[i + 1] == sorted[i] + 1) i++;
            parts.Add(start == sorted[i] ? start.ToString() : $"{start}-{sorted[i]}");
            i++;
        }
        return string.Join(",", parts);
    }
}
