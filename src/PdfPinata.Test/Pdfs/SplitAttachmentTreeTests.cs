using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.IO;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Pdfs;

/// <summary>
///   Removing and adding a file where the <c>/EmbeddedFiles</c> name tree is split into
///   <c>/Kids</c> (ISO 32000-1 7.9.6), as other programs write it for a document with many files.
/// </summary>
public class SplitAttachmentTreeTests
{
    /// <summary>
    ///   The names of the tree <see cref="Written"/> makes. The first leaf is a kid of the root and the
    ///   other two are a level further down.
    /// </summary>
    private static readonly string[] Names = ["b.txt", "d.txt", "f.txt", "h.txt", "j.txt"];

    [Test]
    [Arguments("b.txt", false)]
    [Arguments("d.txt", false)]
    [Arguments("f.txt", false)]
    [Arguments("h.txt", false)]
    [Arguments("j.txt", false)]
    [Arguments("b.txt", true)]
    [Arguments("f.txt", true)]
    [Arguments("j.txt", true)]
    public void AFileBelowTheRootCanBeRemoved(string name, bool incremental)
    {
        var reread = Changed(Written(Names), incremental,
            document => document.Attachments.Remove(Named(document, name)).Should().BeTrue());

        ShouldHold(reread, [..Names.Where(other => other != name)]);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ANodeLeftEmptyIsTakenOutAndSoIsOneLeftWithNoKids(bool incremental)
    {
        var reread = Changed(Written(Names), incremental, document =>
        {
            foreach (var name in new[] { "f.txt", "j.txt", "h.txt" })
                document.Attachments.Remove(Named(document, name)).Should().BeTrue();
        });

        ShouldHold(reread, "b.txt", "d.txt");
        Root(reread).Elements.GetArray("/Kids").Elements.Count.Should().Be(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void AFileCanBeAddedAfterEveryOtherIsRemoved(bool incremental)
    {
        var emptied = ChangedBytes(Written(Names), incremental, document =>
        {
            foreach (var file in document.Attachments.ToList())
                document.Attachments.Remove(file).Should().BeTrue();
        });
        Saved.Open(emptied).Attachments.Should().BeEmpty();
        Root(Saved.Open(emptied)).Elements.ContainsKey("/Kids").Should().BeFalse();

        ShouldHold(Changed(emptied, incremental, document => document.Attachments.Add("new.txt", [1])), "new.txt");
    }

    [Test]
    [Arguments("a.txt", false)]
    [Arguments("c.txt", false)]
    [Arguments("e.txt", false)]
    [Arguments("g.txt", false)]
    [Arguments("i.txt", false)]
    [Arguments("z.txt", false)]
    [Arguments("r\u00e9sum\u00e9.txt", false)]
    [Arguments("a.txt", true)]
    [Arguments("e.txt", true)]
    [Arguments("z.txt", true)]
    public void AnAddedFileIsFoundThroughTheLimits(string name, bool incremental)
    {
        var reread = Changed(Written(Names), incremental, document => document.Attachments.Add(name, [1]));

        ShouldHold(reread, [..Names, name]);
        Root(reread).Elements.ContainsKey("/Names").Should().BeFalse("a root has kids or names, not both");
    }

    [Test]
    public void KeysAreOrderedByTheirBytes()
    {
        // The accented name is written as UTF-16, so its bytes come after every ASCII name's.
        string[] names = ["a.txt", "b.txt", "x.txt", "z.txt", "r\u00e9sum\u00e9.txt"];

        var removed = Changed(Written(names), incremental: false,
            document => document.Attachments.Remove(Named(document, "x.txt")).Should().BeTrue());
        var added = Changed(Written(names), incremental: false, document => document.Attachments.Add("zz.txt", [1]));

        ShouldHold(removed, "a.txt", "b.txt", "z.txt", "r\u00e9sum\u00e9.txt");
        ShouldHold(added, [..names, "zz.txt"]);
    }

    [Test]
    public void ANodeThatDoesNotChangeIsNotInTheAppendedRevision()
    {
        var original = Written(Names);

        // "h.txt" is a limit of its own leaf and of no node above it.
        var updated = Revisions.AppendChange(original,
            document => document.Attachments.Remove(Named(document, "h.txt")));

        Revisions.Appended(updated, original.Length).Should().Contain("[(f.txt)(f.txt)]")
            .And.NotContain("/Kids").And.NotContain("(b.txt)").And.NotContain("(j.txt)");
    }

    // ── Arranging ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    ///   A document whose tree has the first two names in a leaf under the root, and the rest in two
    ///   leaves a level further down.
    /// </summary>
    private static byte[] Written(string[] names)
    {
        var document = new PdfDocument();
        document.AddPage();

        var middle = Node(document, names[2], names[^1], "/Kids",
            Leaf(document, names[2..^1]).Reference, Leaf(document, names[^1..]).Reference);
        var root = new PdfDictionary(document)
        {
            Elements = { ["/Kids"] = new PdfArray(document, Leaf(document, names[..2]).Reference, middle.Reference) }
        };
        document.Internals.Catalog.Elements["/Names"] =
            new PdfDictionary(document) { Elements = { ["/EmbeddedFiles"] = root } };

        return Saved.Bytes(document);
    }

    private static PdfDictionary Leaf(PdfDocument document, string[] names) =>
        Node(document, names[0], names[^1], "/Names",
            [..names.SelectMany(name => new PdfItem[]
                { new PdfString(name), document.Attachments.Embed(name, [1, 2, 3]).Reference })]);

    private static PdfDictionary Node(PdfDocument document, string low, string high, string key, params PdfItem[] items)
    {
        var node = new PdfDictionary(document)
        {
            Elements =
            {
                ["/Limits"] = new PdfArray(document, new PdfString(low), new PdfString(high)),
                [key] = new PdfArray(document, items)
            }
        };
        document.Internals.AddObject(node);
        return node;
    }

    private static PdfDocument Changed(byte[] original, bool incremental, Action<PdfDocument> change) =>
        Saved.Open(ChangedBytes(original, incremental, change));

    private static byte[] ChangedBytes(byte[] original, bool incremental, Action<PdfDocument> change)
    {
        if (incremental)
            return Revisions.AppendChange(original, change);

        var document = Pdf.IO.PdfReader.Open(new MemoryStream(original), PdfDocumentOpenMode.Modify);
        change(document);
        return Saved.Bytes(document);
    }

    private static PdfFileSpecification Named(PdfDocument document, string name) =>
        document.Attachments.Single(file => file.FileName == name);

    // ── Reading the tree the way a reader does ──────────────────────────────────────────────────

    private static void ShouldHold(PdfDocument document, params string[] names)
    {
        document.Attachments.Select(file => file.FileName).Should().BeEquivalentTo(names);

        var root = Root(document);
        CheckNode(root, isRoot: true);
        foreach (var name in names)
            IsFound(root, BytesOf(new PdfString(name))).Should().BeTrue("{0} is listed", name);
    }

    private static PdfDictionary Root(PdfDocument document) =>
        document.Internals.Catalog.Elements.GetDictionary("/Names").Elements.GetDictionary("/EmbeddedFiles");

    /// <summary>Checks the node and those below it, and answers their keys in order.</summary>
    private static List<byte[]> CheckNode(PdfDictionary node, bool isRoot)
    {
        var keys = node.Elements.GetArray("/Kids") is { } kids
            ? Enumerable.Range(0, kids.Elements.Count)
                .SelectMany(index => CheckNode(kids.Elements.GetDictionary(index), isRoot: false)).ToList()
            : Keys(node);

        keys.Should().NotBeEmpty();
        keys.Should().BeInAscendingOrder(Comparer<byte[]>.Create(Compare));
        if (isRoot)
        {
            node.Elements.ContainsKey("/Limits").Should().BeFalse();
        }
        else
        {
            var limits = node.Elements.GetArray("/Limits");
            BytesOf(limits.Elements[0]).Should().Equal(keys[0]);
            BytesOf(limits.Elements[1]).Should().Equal(keys[^1]);
        }

        return keys;
    }

    private static bool IsFound(PdfDictionary node, byte[] key)
    {
        if (node.Elements.GetArray("/Limits") is { } limits
            && (Compare(key, BytesOf(limits.Elements[0])) < 0 || Compare(key, BytesOf(limits.Elements[1])) > 0))
            return false;

        return node.Elements.GetArray("/Kids") is { } kids
            ? Enumerable.Range(0, kids.Elements.Count).Any(index => IsFound(kids.Elements.GetDictionary(index), key))
            : Keys(node).Any(other => Compare(other, key) == 0);
    }

    private static List<byte[]> Keys(PdfDictionary leaf)
    {
        var names = leaf.Elements.GetArray("/Names");
        return [..Enumerable.Range(0, names.Elements.Count / 2).Select(index => BytesOf(names.Elements[2 * index]))];
    }

    private static int Compare(byte[] left, byte[] right) => left.AsSpan().SequenceCompareTo(right);

    /// <summary>The bytes of a string as the file has them.</summary>
    private static byte[] BytesOf(PdfItem item)
    {
        var text = (PdfString)item;
        return text.Encoding == PdfStringEncoding.Unicode
            ? [0xFE, 0xFF, ..System.Text.Encoding.BigEndianUnicode.GetBytes(text.Value)]
            : System.Text.Encoding.Latin1.GetBytes(text.Value);
    }
}
