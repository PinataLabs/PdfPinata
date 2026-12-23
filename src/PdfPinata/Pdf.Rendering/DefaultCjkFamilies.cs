using System;
using System.Collections.Generic;
using PdfPinata.Internal;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The families asked for a character a composite font with no font program shows and its face
/// lacks, where <c>GlobalFontSettings.FontFallback</c> is not set: for each of Adobe's five CJK
/// orderings, the families Windows, macOS and Linux distributions install for its language.
/// </summary>
/// <remarks>
/// <para>
/// Such a font names a family few machines have, such as HeiseiMin-W3, and a resolver built on
/// <c>FontResolverBase</c> answers one it does not have with a face of its own, which has no glyph
/// for the text. So without a fallback the text was not drawn on a machine that has a Japanese face
/// all the same. pdf.js and PDFium both keep lists like these.
/// </para>
/// <para>
/// This is page rendering's alone and is read only here: a null <c>FontFallback</c> still means
/// nothing about coverage is looked at when text is written or measured. A serif font, by its
/// descriptor's flags, asks for the serif families first and then the sans-serif ones, and any
/// other the other way round.
/// </para>
/// </remarks>
internal static class DefaultCjkFamilies
{
    private static readonly string[] JapanSerif = ["Yu Mincho", "MS Mincho", "Hiragino Mincho ProN", "Noto Serif CJK JP", "Noto Serif JP", "Source Han Serif JP", "IPAexMincho", "IPAMincho"];
    private static readonly string[] JapanSans = ["Yu Gothic", "MS Gothic", "Meiryo", "Hiragino Sans", "Hiragino Kaku Gothic ProN", "Noto Sans CJK JP", "Noto Sans JP", "Source Han Sans JP", "IPAexGothic", "IPAGothic"];
    private static readonly string[] ChinaSerif = ["SimSun", "NSimSun", "Songti SC", "STSong", "Noto Serif CJK SC", "Noto Serif SC", "Source Han Serif SC", "AR PL UMing CN"];
    private static readonly string[] ChinaSans = ["Microsoft YaHei", "SimHei", "PingFang SC", "Heiti SC", "Noto Sans CJK SC", "Noto Sans SC", "Source Han Sans SC", "WenQuanYi Micro Hei", "WenQuanYi Zen Hei"];
    private static readonly string[] TaiwanSerif = ["PMingLiU", "MingLiU", "Songti TC", "LiSong Pro", "Noto Serif CJK TC", "Noto Serif TC", "Source Han Serif TC", "AR PL UMing TW"];
    private static readonly string[] TaiwanSans = ["Microsoft JhengHei", "PingFang TC", "Heiti TC", "Noto Sans CJK TC", "Noto Sans TC", "Source Han Sans TC", "WenQuanYi Micro Hei"];
    private static readonly string[] KoreaSerif = ["Batang", "AppleMyungjo", "Noto Serif CJK KR", "Noto Serif KR", "Source Han Serif KR", "Nanum Myeongjo", "UnBatang"];
    private static readonly string[] KoreaSans = ["Malgun Gothic", "Gulim", "Dotum", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Noto Sans KR", "Source Han Sans KR", "NanumGothic", "UnDotum"];

    private static readonly Dictionary<(string, bool), string[]> Lists = new()
    {
        [("Japan1", true)] = [.. JapanSerif, .. JapanSans],
        [("Japan1", false)] = [.. JapanSans, .. JapanSerif],
        [("GB1", true)] = [.. ChinaSerif, .. ChinaSans],
        [("GB1", false)] = [.. ChinaSans, .. ChinaSerif],
        [("CNS1", true)] = [.. TaiwanSerif, .. TaiwanSans],
        [("CNS1", false)] = [.. TaiwanSans, .. TaiwanSerif],
        [("Korea1", true)] = [.. KoreaSerif, .. KoreaSans],
        [("Korea1", false)] = [.. KoreaSans, .. KoreaSerif],
        [("KR", true)] = [.. KoreaSerif, .. KoreaSans],
        [("KR", false)] = [.. KoreaSans, .. KoreaSerif],
    };

    /// <summary>The families for an ordering, the same instance each time, or null for an ordering not one of the five.</summary>
    internal static string[] For(string ordering, bool isSerif) =>
        ordering != null && Lists.TryGetValue((ordering, isSerif), out var families) ? families : null;
}

/// <summary>
/// Of a list of families, those the font resolver serves a face for that no family before it in
/// the list was served, in order. A resolver that answers every family it lacks with one face of
/// its own then has that face read once, and not once for each family.
/// </summary>
internal sealed class DistinctFaces : IFontData
{
    private DistinctFaces(string[] families) => Families = families;

    public string[] Families { get; }

    public long HeldBytes => 64 + 8L * Families.Length;

    public long ReadBytes => HeldBytes;

    /// <exception cref="UnsetSeamException">No resolver is set.</exception>
    public static DistinctFaces Of(string[] families)
    {
        var resolver = RequiredSeams.FontResolver;
        var faces = new HashSet<string>(StringComparer.Ordinal);
        var distinct = new List<string>();
        foreach (var family in families)
        {
            try
            {
                if (resolver.ResolveTypeface(family, false, false)?.FaceName is { } face && faces.Add(face))
                    distinct.Add(family);
            }
            catch (Exception ex) when (!Unrecoverable.Is(ex))
            {
                // A family the resolver cannot answer is one it does not serve.
            }
        }

        return new DistinctFaces(distinct.ToArray());
    }
}
