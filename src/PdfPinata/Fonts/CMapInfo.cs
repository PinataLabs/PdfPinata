#region Copyright
//
// Authors:
//   Stefan Lange
//
// Copyright (c) 2005-2016 empira Software GmbH, Cologne Area (Germany)
//
// http://www.PdfPinata.com
// http://sourceforge.net/projects/pdfsharp
//
// Permission is hereby granted, free of charge, to any person obtaining a
// copy of this software and associated documentation files (the "Software"),
// to deal in the Software without restriction, including without limitation
// the rights to use, copy, modify, merge, publish, distribute, sublicense,
// and/or sell copies of the Software, and to permit persons to whom the
// Software is furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included
// in all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
// THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
// FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER 
// DEALINGS IN THE SOFTWARE.
#endregion

using System;
using System.Diagnostics;
using System.Collections.Generic;
using PdfPinata.Fonts.OpenType;
using PdfPinata.Pdf.Internal;

namespace PdfPinata.Fonts;

/// <summary>
/// Helper class that determines the characters used in a particular font.
/// </summary>
internal class CMapInfo
{
    public CMapInfo(OpenTypeDescriptor descriptor)
    {
        Debug.Assert(descriptor != null);
        Descriptor = descriptor;
    }
    internal OpenTypeDescriptor Descriptor;

    /// <summary>
    /// Adds the characters of the specified string to the hashtable.
    /// </summary>
    public void AddChars(string text)
    {
        if (text == null)
            return;

        var symbol = Descriptor.FontFace.cmap.symbol;
        var length = text.Length;
        for (var idx = 0; idx < length; idx++)
        {
            var ch = text[idx];
            if (CharacterToGlyphIndex.ContainsKey(ch))
                continue;

            var ch2 = ch;
            if (symbol)
            {
                // Remap ch for symbol fonts.
                ch2 = (char)(ch | (Descriptor.FontFace.os2.usFirstCharIndex & 0xFF00));  // @@@ refactor
            }
            var glyphIndex = Descriptor.CharCodeToGlyphIndex(ch2);
            CharacterToGlyphIndex.Add(ch, glyphIndex);
            GlyphIndices[glyphIndex] = null;
            MinChar = (char)Math.Min(MinChar, ch);
            MaxChar = (char)Math.Max(MaxChar, ch);
        }
    }

    /// <summary>
    /// Adds the glyphs of a shaped run, and what each of them stands for.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The counterpart of <see cref="AddChars"/> for text that went through a shaper, and it has to
    /// be a counterpart rather than an addition: a shaper chooses glyphs the <c>cmap</c> never
    /// would. A ligature or a composed accent is one glyph standing for characters that each have a
    /// glyph of their own, and recording the characters' glyphs instead would embed and describe
    /// glyphs the page does not draw while leaving out the one it does.
    /// </para>
    /// <para>
    /// The characters a glyph stands for are read from the cluster indices around it, which is the
    /// only place that information exists. <c>/ToUnicode</c> holds one reading for each glyph, so
    /// where a glyph turns up meaning two different things, <see cref="GlyphReading"/> says which
    /// of them it keeps.
    /// </para>
    /// <para>
    /// A glyph that is the whole of a cluster of one character is read through <c>/ToUnicode</c>, so
    /// the first such reading stays, whatever is drawn later. A later one that differs, and every
    /// cluster that is not one glyph for one character, is not read through it: see
    /// <see cref="SpeaksFor"/>. Among those the choice does not depend on which was drawn first.
    /// </para>
    /// </remarks>
    public void AddShapedRun(ShapedRun run, string text)
    {
        if (run == null || text == null)
            return;

        var glyphs = run.Glyphs;
        for (var idx = 0; idx < glyphs.Count;)
        {
            var end = TextShaping.ClusterEnd(run, idx);
            var characters = TextShaping.CharactersOf(run, idx, text);
            var use = UseOf(TextShaping.WithoutJoiningControls(characters), end - idx);

            for (; idx < end; idx++)
            {
                int glyphIndex = glyphs[idx].GlyphId;
                GlyphIndices[glyphIndex] = null;
                if (characters.Length == 0)
                    continue;

                var reading = new GlyphReading(characters, use);
                if (!_glyphReadings.TryGetValue(glyphIndex, out var known) || reading.Replaces(known))
                    _glyphReadings[glyphIndex] = reading;
            }
        }
    }

    /// <summary>
    /// Whether <c>/ToUnicode</c> gives the cluster at glyph <paramref name="index"/> of a run already
    /// added the characters it stands for, so that nothing else has to.
    /// </summary>
    internal bool SpeaksFor(ShapedRun run, int index, string text)
    {
        var characters = TextShaping.CharactersOf(run, index, text);

        // A cluster outside the text stands for nothing that could be said.
        if (characters.Length == 0)
            return true;

        characters = TextShaping.WithoutJoiningControls(characters);
        if (UseOf(characters, TextShaping.ClusterEnd(run, index) - index) != GlyphUse.OneCharacter)
            return false;

        // Every character a face lacks is drawn as .notdef, and a string of them is left in one piece.
        var glyph = run.Glyphs[index].GlyphId;
        return glyph == 0 || _glyphReadings.TryGetValue(glyph, out var known) && known.ReadsAs(characters);
    }

    private static GlyphUse UseOf(string characters, int glyphs)
    {
        if (characters.Length == 0)
            return GlyphUse.NothingVisible;

        if (glyphs > 1)
            return GlyphUse.PartOfCluster;

        var isOneCharacter = characters.Length == 1
                             || characters.Length == 2 && char.IsSurrogatePair(characters[0], characters[1]);
        return isOneCharacter ? GlyphUse.OneCharacter : GlyphUse.SeveralCharacters;
    }

    /// <summary>
    /// Adds the glyphIndices to the hashtable.
    /// </summary>
    public void AddGlyphIndices(string glyphIndices)
    {
        if (glyphIndices == null)
            return;

        var length = glyphIndices.Length;
        for (var idx = 0; idx < length; idx++)
        {
            int glyphIndex = glyphIndices[idx];
            GlyphIndices[glyphIndex] = null;
        }
    }

    /// <summary>
    /// Adds a ANSI characters.
    /// </summary>
    internal void AddAnsiChars()
    {
        var ansi = new byte[256 - 32];
        for (var idx = 0; idx < 256 - 32; idx++)
            ansi[idx] = (byte)(idx + 32);
        var text = PdfEncoders.WinAnsiEncoding.GetString(ansi, 0, ansi.Length);
        AddChars(text);
    }

    internal bool Contains(char ch)
    {
        return CharacterToGlyphIndex.ContainsKey(ch);
    }

    public char[] Chars
    {
        get
        {
            var chars = new char[CharacterToGlyphIndex.Count];
            CharacterToGlyphIndex.Keys.CopyTo(chars, 0);
            Array.Sort(chars);
            return chars;
        }
    }

    public int[] GetGlyphIndices()
    {
        var indices = new int[GlyphIndices.Count];
        GlyphIndices.Keys.CopyTo(indices, 0);
        Array.Sort(indices);
        return indices;
    }

    public char MinChar = char.MaxValue;
    public char MaxChar = char.MinValue;
    public Dictionary<char, int> CharacterToGlyphIndex = new();
    public Dictionary<int, object> GlyphIndices = new();

    /// <summary>
    /// What each glyph of a shaped run stands for, which is not always one character. Filled by
    /// <see cref="AddShapedRun"/> and read by the <c>/ToUnicode</c> writer, which is the only
    /// place a ligature can be told apart from the characters it swallowed.
    /// </summary>
    private readonly Dictionary<int, GlyphReading> _glyphReadings = new();

    /// <summary>
    /// Every glyph this font has been asked to draw, with the characters it stands for - the two
    /// sources merged, and the shorter reading of a glyph preferred over the longer.
    /// </summary>
    internal Dictionary<int, string> GlyphMeanings()
    {
        var meanings = new Dictionary<int, string>();

        foreach (var entry in CharacterToGlyphIndex)
            meanings[entry.Value] = entry.Key.ToString();

        foreach (var entry in _glyphReadings)
        {
            if (!meanings.TryGetValue(entry.Key, out var known) || entry.Value.Characters.Length < known.Length)
                meanings[entry.Key] = entry.Value.Characters;
        }

        return meanings;
    }

    /// <summary>
    /// How a glyph was used where it was given a reading, from the use that says least about the glyph
    /// on its own to the one that says most.
    /// </summary>
    private enum GlyphUse
    {
        /// <summary>For joining controls alone, which a shaper may draw as an empty glyph.</summary>
        NothingVisible,

        /// <summary>One of several glyphs that stand for the characters between them.</summary>
        PartOfCluster,

        /// <summary>Alone for several characters, as a ligature is.</summary>
        SeveralCharacters,

        /// <summary>Alone for one character.</summary>
        OneCharacter
    }

    /// <summary>
    /// The characters a glyph was drawn for, and how it was used there.
    /// </summary>
    private readonly record struct GlyphReading(string Characters, GlyphUse Use)
    {
        /// <summary>
        /// Whether this reading is the one to keep of the two.
        /// </summary>
        /// <remarks>
        /// The use that says more about the glyph wins: a dotless letter drawn alone is that letter,
        /// though the glyph is also the base of a dotted one. Between equal uses the shorter reading
        /// wins, and between equal lengths the lower one, so that neither depends on which was drawn
        /// first. A glyph alone for one character keeps that character, because it has been shown
        /// with nothing but <c>/ToUnicode</c> to say what it is.
        /// </remarks>
        public bool Replaces(GlyphReading known)
        {
            if (Use != known.Use)
                return Use > known.Use;

            if (Use == GlyphUse.OneCharacter && !known.ReadsAs(TextShaping.WithoutJoiningControls(Characters)))
                return false;

            return Characters.Length != known.Characters.Length
                ? Characters.Length < known.Characters.Length
                : Use != GlyphUse.OneCharacter && string.CompareOrdinal(Characters, known.Characters) < 0;
        }

        /// <summary>
        /// Whether a reader given this reading has read <paramref name="characters"/>, which hold no
        /// joining controls.
        /// </summary>
        /// <remarks>
        /// One space is as good as another. Faces draw U+0020 and U+00A0 with one glyph, and naming
        /// each of them would split the text at every no-break space to say nothing a reader shows.
        /// </remarks>
        public bool ReadsAs(string characters)
        {
            var mine = TextShaping.WithoutJoiningControls(Characters);
            return mine == characters || string.IsNullOrWhiteSpace(mine) && string.IsNullOrWhiteSpace(characters);
        }
    }
}
