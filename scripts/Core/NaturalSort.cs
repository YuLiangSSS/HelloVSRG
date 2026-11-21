namespace HelloVSRG.Core;

/// <summary>
/// 自然排序（Natural sort）：数字段按数值比较（"1" &lt; "2" &lt; "10"），
/// 其余字符按忽略大小写的字典序。
/// 用于难度名这类「人类写的编号」字符串，避免 1, 10, 11, 2 的纯字典序。
/// </summary>
public static class NaturalSort
{
    public static int Compare(string? a, string? b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a is null) return -1;
        if (b is null) return 1;

        int ia = 0, ib = 0;
        while (ia < a.Length && ib < b.Length)
        {
            char ca = a[ia], cb = b[ib];
            bool da = char.IsDigit(ca), db = char.IsDigit(cb);

            if (da && db)
            {
                // 各读出一整段数字，跳过前导零后：先比位数、再比字典序（等价于数值比较）
                int sa = ia, sb = ib;
                while (ia < a.Length && char.IsDigit(a[ia])) ia++;
                while (ib < b.Length && char.IsDigit(b[ib])) ib++;

                string na = a.Substring(sa, ia - sa).TrimStart('0');
                string nb = b.Substring(sb, ib - sb).TrimStart('0');
                if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);

                int c = string.CompareOrdinal(na, nb);
                if (c != 0) return c;
                // 数值相等（如 "01" vs "1"）继续往后比
            }
            else
            {
                int c = char.ToLowerInvariant(ca).CompareTo(char.ToLowerInvariant(cb));
                if (c != 0) return c;
                ia++;
                ib++;
            }
        }

        // 一方已耗尽：短的在前
        return (a.Length - ia).CompareTo(b.Length - ib);
    }
}
