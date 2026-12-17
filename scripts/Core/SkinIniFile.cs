using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HelloVSRG.Core;

/// <summary>
/// 按 [Mania] 段/key 数修改 skin.ini 的原文，保留其它段、注释和原有换行。
/// </summary>
public static class SkinIniFile
{
    /// <summary>设置某个 [Mania] 段的某个键。value 为 null 时删掉该行（回到默认值）。</summary>
    public static bool SetManiaValue(string path, int keyCount, string key, string? value)
    {
        if (!File.Exists(path)) return false;

        byte[] bytes = File.ReadAllBytes(path);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        string text = bom
            ? Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
            : Encoding.UTF8.GetString(bytes);

        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = new List<string>(text.Replace("\r\n", "\n").Split('\n'));

        int sectionStart = -1, sectionEnd = -1;
        for (int i = 0; i < lines.Count;)
        {
            if (IsSectionHeader(lines[i]))
            {
                int end = i + 1;
                while (end < lines.Count && !IsSectionHeader(lines[end])) end++;
                if (SectionKeys(lines, i, end) == keyCount)
                {
                    sectionStart = i;
                    sectionEnd = end;
                    break;
                }
                i = end;
                continue;
            }
            i++;
        }

        bool changed = false;
        if (sectionStart < 0)
        {
            if (value == null) return false;
            if (lines.Count > 0 && lines[^1].Length > 0) lines.Add("");
            lines.Add("[Mania]");
            lines.Add($"Keys: {keyCount}");
            lines.Add($"{key}: {value}");
            changed = true;
        }
        else
        {
            int existing = -1;
            for (int i = sectionStart + 1; i < sectionEnd; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
                int colon = line.IndexOf(':');
                if (colon > 0 && line[..colon].Trim().Equals(key, StringComparison.Ordinal))
                {
                    existing = i;
                    break;
                }
            }

            if (value == null)
            {
                if (existing >= 0)
                {
                    lines.RemoveAt(existing);
                    changed = true;
                }
            }
            else if (existing >= 0)
            {
                string old = lines[existing];
                string indent = old[..(old.Length - old.TrimStart().Length)];
                lines[existing] = $"{indent}{key}: {value}";
                changed = true;
            }
            else
            {
                int insert = sectionEnd;
                while (insert > sectionStart + 1 && lines[insert - 1].Trim().Length == 0) insert--;
                lines.Insert(insert, $"{key}: {value}");
                changed = true;
            }
        }

        if (!changed) return false;

        string output = string.Join("\n", lines);
        if (newline == "\r\n") output = output.Replace("\n", "\r\n");
        File.WriteAllText(path, output, new UTF8Encoding(bom));
        return true;
    }

    private static bool IsSectionHeader(string line)
        => line.TrimStart().StartsWith("[", StringComparison.Ordinal);

    private static int SectionKeys(List<string> lines, int start, int end)
    {
        for (int i = start + 1; i < end; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            if (!line[..colon].Trim().Equals("Keys", StringComparison.OrdinalIgnoreCase)) continue;
            return int.TryParse(line[(colon + 1)..].Trim(), out int keys) ? keys : 0;
        }
        return 0;
    }
}
