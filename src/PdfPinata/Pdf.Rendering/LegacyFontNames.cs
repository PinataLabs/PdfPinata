using System.Collections.Generic;
using System.Text;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The family a composite font's <c>/BaseFont</c> names where its producer wrote the name in the
/// legacy code page of the font's ordering, as some Japanese producers write <c>ＭＳ 明朝</c> in
/// Shift-JIS.
/// </summary>
/// <remarks>
/// <para>
/// A name is bytes, one character to a byte here, so such a name reached the font resolver as
/// mojibake and found no family. It is decoded by the predefined CMap of the ordering's code page
/// and the characters of that CMap's ordering, the data the library already has for composite fonts:
/// <c>90ms-RKSJ-H</c> for Adobe-Japan1, <c>GBK-EUC-H</c> for Adobe-GB1, <c>ETenms-B5-H</c> for
/// Adobe-CNS1 and <c>KSCms-UHC-H</c> for Adobe-Korea1 and Adobe-KR.
/// </para>
/// <para>
/// A font resolver built on <c>FontResolverBase</c> knows a family by its English name, so the
/// localized names of the families Windows installs for each of the four are given theirs, as
/// PDFium and pdf.js match the Japanese and Chinese ones. Any other name is asked for decoded.
/// </para>
/// </remarks>
internal static class LegacyFontNames
{
    private static readonly Dictionary<string, string> CodePageOf = new()
    {
        ["Japan1"] = "/90ms-RKSJ-H",
        ["GB1"] = "/GBK-EUC-H",
        ["CNS1"] = "/ETenms-B5-H",
        ["Korea1"] = "/KSCms-UHC-H",
        ["KR"] = "/KSCms-UHC-H",
    };

    /// <summary>By the decoded name with its spaces taken out and its full-width Latin letters made ASCII.</summary>
    private static readonly Dictionary<string, string> EnglishOf = new()
    {
        ["MS明朝"] = "MS Mincho",
        ["MSP明朝"] = "MS PMincho",
        ["MSゴシック"] = "MS Gothic",
        ["MSPゴシック"] = "MS PGothic",
        ["游明朝"] = "Yu Mincho",
        ["游ゴシック"] = "Yu Gothic",
        ["メイリオ"] = "Meiryo",
        ["宋体"] = "SimSun",
        ["新宋体"] = "NSimSun",
        ["黑体"] = "SimHei",
        ["楷体"] = "KaiTi",
        ["楷体_GB2312"] = "KaiTi",
        ["仿宋"] = "FangSong",
        ["仿宋_GB2312"] = "FangSong",
        ["微软雅黑"] = "Microsoft YaHei",
        ["細明體"] = "MingLiU",
        ["新細明體"] = "PMingLiU",
        ["標楷體"] = "DFKai-SB",
        ["微軟正黑體"] = "Microsoft JhengHei",
        ["굴림"] = "Gulim",
        ["굴림체"] = "GulimChe",
        ["돋움"] = "Dotum",
        ["돋움체"] = "DotumChe",
        ["바탕"] = "Batang",
        ["바탕체"] = "BatangChe",
        ["맑은고딕"] = "Malgun Gothic",
    };

    /// <summary>
    /// The family to ask for: the name as it is where it is ASCII, or where it cannot be decoded
    /// whole in the ordering's code page; otherwise decoded, or the English name of what it decodes to.
    /// </summary>
    /// <param name="name">The family as <c>/BaseFont</c> writes it, one character to a byte.</param>
    /// <param name="ordering">The font's ordering, as <c>/CIDSystemInfo</c> writes it, or null.</param>
    internal static string FamilyOf(string name, string ordering)
    {
        if (!HasHighBytes(name) || ordering == null || !CodePageOf.TryGetValue(ordering, out var codePage)
            || PredefinedCidMaps.Of(codePage) is not { } cids || PredefinedCidMaps.CharactersOf(PredefinedCidMaps.OrderingOf(codePage)) is not { } characters)
        {
            return name;
        }

        var decoded = new StringBuilder(name.Length);
        for (var at = 0; at < name.Length; at++)
        {
            int cid;
            if (name[at] < 0x80)
                cid = -1;
            else if (at + 1 < name.Length && cids.CidOf((uint)(name[at] << 8 | name[at + 1])) is > 0 and var pair)
                (cid, at) = (pair, at + 1);
            else if (cids.CidOf(name[at]) is > 0 and var single)
                cid = single;
            else
                return name;

            var character = cid < 0 ? name[at] : characters.Of(cid);
            if (character <= 0)
                return name;
            decoded.Append(char.ConvertFromUtf32(character));
        }

        var text = decoded.ToString();
        return EnglishOf.TryGetValue(Key(text), out var english) ? english : text;
    }

    private static bool HasHighBytes(string name)
    {
        foreach (var c in name)
        {
            if (c >= 0x80)
                return true;
        }

        return false;
    }

    private static string Key(string text)
    {
        var key = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is ' ' or '　')
                continue;
            key.Append(c is >= 'Ａ' and <= 'Ｚ' ? (char)(c - 0xFF21 + 'A') : c);
        }

        return key.ToString();
    }
}
