using System;
using System.Collections.Generic;
using System.Linq;
using PdfPinata.Pdf.Internal;

namespace PdfPinata.Pdf.Advanced;

/// <summary>
/// Reads and changes a name tree — the sorted, possibly-nested mapping from string to object that ISO 32000-1
/// 7.9.6 defines, and that the catalog's <c>/Names</c> dictionary holds one of per kind of thing a
/// document can name.
/// </summary>
/// <remarks>
/// Two kinds are read here, and <c>/EmbeddedFiles</c> is changed too. <c>/Dests</c> holds the destinations a link can point at by name, and
/// <c>/EmbeddedFiles</c> holds the files a document carries. The tree is the same shape in both
/// cases and was walked twice before this existed; it is one walk now, so a tree that leads back
/// into itself is guarded against once rather than in each reader that forgets to.
/// </remarks>
internal static class PdfNameTree
{
    /// <summary>
    /// How far down a tree to go before giving up on it.
    /// </summary>
    /// <remarks>
    /// A depth cap alone is not enough to make a walk terminate cheaply, and it is worth saying why,
    /// because it reads as though it is. Depth bounds how far down a path goes; it does not bound how
    /// many paths there are. A node listing itself twice among its own kids doubles the work at every
    /// level, so a document of a few hundred bytes reaches 2^32 node visits before the cap stops it —
    /// which is a hang rather than a refusal. What bounds the work is entering each node once; the cap
    /// is kept for the honest tree that is merely absurdly deep.
    /// </remarks>
    internal const int MaxDepth = 32;

    /// <summary>
    /// The root of one of the catalog's name trees, or null if the document has none of that kind.
    /// </summary>
    internal static PdfDictionary Root(PdfDocument document, string kind)
    {
        var names = document?.Catalog?.Elements.GetDictionary("/Names");
        return names?.Elements.GetDictionary(kind);
    }

    /// <summary>
    /// Every name one of the catalog's name trees holds, with what it stands for, as it is written
    /// rather than resolved.
    /// </summary>
    internal static IEnumerable<KeyValuePair<string, PdfItem>> Enumerate(PdfDocument document, string kind)
    {
        var root = Root(document, kind);
        return root == null
            ? []
            : Walk(root, 0, []);
    }

    /// <summary>
    /// Every name a node holds and every name the nodes below it hold, in the order written.
    /// </summary>
    /// <param name="node">The node to read.</param>
    /// <param name="depth">How far down the tree this node is.</param>
    /// <param name="seen">
    /// The nodes already entered. A name tree is a tree, so a node reached twice is a malformed
    /// document rather than a shared subtree — and reading it a second time would at best repeat every
    /// name below it and at worst never finish. See <see cref="MaxDepth"/>.
    /// </param>
    internal static IEnumerable<KeyValuePair<string, PdfItem>> Walk(PdfDictionary node, int depth,
        HashSet<PdfDictionary> seen)
    {
        foreach (var (name, leaves, index) in Places(node, depth, seen))
            yield return new KeyValuePair<string, PdfItem>(name, leaves.Elements[index]);
    }

    /// <summary>
    /// As <see cref="Walk"/>, but answers the array each value stands in and its index there, for a
    /// reader that puts something in its place.
    /// </summary>
    internal static IEnumerable<(string Name, PdfArray Leaves, int Index)> Places(PdfDictionary node, int depth,
        HashSet<PdfDictionary> seen)
    {
        if (node == null || depth > MaxDepth || !seen.Add(node))
            yield break;

        foreach (var entry in LeavesOf(node))
            yield return entry;

        var kids = node.Elements.GetArray("/Kids");
        if (kids == null)
            yield break;

        for (var idx = 0; idx < kids.Elements.Count; idx++)
        {
            foreach (var entry in Places(kids.Elements.GetDictionary(idx), depth + 1, seen))
                yield return entry;
        }
    }

    /// <summary>
    /// The names a node holds itself, in the order written. An odd one at the end has no value,
    /// and a key that is not a string names nothing.
    /// </summary>
    private static IEnumerable<(string Name, PdfArray Leaves, int Index)> LeavesOf(PdfDictionary node)
    {
        var leaves = node.Elements.GetArray("/Names");
        if (leaves == null)
            yield break;

        var count = leaves.Elements.Count;
        for (var idx = 0; idx + 1 < count; idx += 2)
        {
            var name = TextOf(leaves.Elements[idx]);
            if (name != null)
                yield return (name, leaves, idx + 1);
        }
    }

    /// <summary>
    /// Takes out every entry whose value is the one meant, wherever in the tree it is, and answers
    /// whether there was one.
    /// </summary>
    /// <param name="root">The root of the tree, or null.</param>
    /// <param name="isMeant">Whether the value at an index of an array of names is the one meant.</param>
    /// <remarks>
    /// Only the nodes above an entry taken out are changed: each has its <c>/Limits</c> brought up to
    /// date, and is taken out itself once nothing is left in it.
    /// </remarks>
    internal static bool Remove(PdfDictionary root, Func<PdfArray, int, bool> isMeant)
    {
        if (!RemoveBelow(root, isMeant, 0, []))
            return false;

        // A root has one of the two, so a root with no kids left is an empty leaf.
        if (root.Elements.GetArray("/Kids") is { Elements.Count: 0 })
        {
            root.Elements.Remove("/Kids");
            if (root.Elements.GetArray("/Names") == null)
                root.Elements.SetObject("/Names", new PdfArray(root.Owner));
        }

        return true;
    }

    private static bool RemoveBelow(PdfDictionary node, Func<PdfArray, int, bool> isMeant, int depth,
        HashSet<PdfDictionary> seen)
    {
        if (node == null || depth > MaxDepth || !seen.Add(node))
            return false;

        var removed = node.Elements.GetArray("/Names") is { } leaves && RemoveLeaves(leaves, isMeant);

        if (node.Elements.GetArray("/Kids") is { } kids)
        {
            for (var idx = kids.Elements.Count - 1; idx >= 0; idx--)
            {
                var kid = kids.Elements.GetDictionary(idx);
                if (!RemoveBelow(kid, isMeant, depth + 1, seen))
                    continue;

                removed = true;
                if (IsEmpty(kid))
                    kids.Elements.RemoveAt(idx);
                else
                    UpdateLimits(kid);
            }
        }

        return removed;
    }

    private static bool RemoveLeaves(PdfArray leaves, Func<PdfArray, int, bool> isMeant)
    {
        var removed = false;
        // Backwards, and two at a time: the array alternates key and value, so removing a pair
        // from the front would renumber every pair after it mid-walk.
        for (var idx = leaves.Elements.Count / 2 * 2 - 2; idx >= 0; idx -= 2)
        {
            if (!isMeant(leaves, idx + 1))
                continue;

            leaves.Elements.RemoveAt(idx + 1);
            leaves.Elements.RemoveAt(idx);
            removed = true;
        }

        return removed;
    }

    private static bool IsEmpty(PdfDictionary node) =>
        node.Elements.GetArray("/Names") is not { Elements.Count: > 1 }
        && node.Elements.GetArray("/Kids") is not { Elements.Count: > 0 };

    /// <summary>
    /// Puts a name in the tree where a reader that goes by <c>/Limits</c> looks for it.
    /// </summary>
    internal static void Add(PdfDictionary root, string name, PdfItem value) =>
        AddBelow(root, new PdfString(name), value, 0, []);

    private static void AddBelow(PdfDictionary node, PdfString name, PdfItem value, int depth,
        HashSet<PdfDictionary> seen)
    {
        seen.Add(node);

        if (depth < MaxDepth && KidFor(node, name, seen) is { } kid)
        {
            AddBelow(kid, name, value, depth + 1, seen);
            UpdateLimits(kid);
            return;
        }

        var leaves = node.Elements.GetArray("/Names");
        if (leaves == null)
        {
            leaves = new PdfArray(node.Owner);
            node.Elements.SetObject("/Names", leaves);
        }

        var at = leaves.Elements.Count;
        for (var idx = 0; idx + 1 < leaves.Elements.Count; idx += 2)
        {
            if (Compare(leaves.Elements[idx], name) > 0)
            {
                at = idx;
                break;
            }
        }

        // The pair goes in together, so the array keeps alternating key and value.
        leaves.Elements.Insert(at, name);
        leaves.Elements.Insert(at + 1, value);
    }

    /// <summary>
    /// The first kid that ends at or after the name, or the last one if the name is after them all.
    /// Null if the node is a leaf.
    /// </summary>
    private static PdfDictionary KidFor(PdfDictionary node, PdfString name, HashSet<PdfDictionary> seen)
    {
        var kids = node.Elements.GetArray("/Kids");
        PdfDictionary last = null;
        for (var idx = 0; idx < (kids?.Elements.Count ?? 0); idx++)
        {
            var kid = kids.Elements.GetDictionary(idx);
            if (kid == null || seen.Contains(kid))
                continue;

            last = kid;
            if (LimitsOf(kid) is var (_, high) && Compare(high, name) >= 0)
                break;
        }

        return last;
    }

    /// <summary>
    /// Writes a node's <c>/Limits</c> from the names below it, unless they say so already, so that a
    /// node that has not changed is not written again by an incremental save.
    /// </summary>
    private static void UpdateLimits(PdfDictionary node)
    {
        if (LimitsOf(node) is not var (low, high))
            return;

        if (node.Elements.GetArray("/Limits") is { Elements.Count: 2 } limits
            && Compare(limits.Elements[0], low) == 0 && Compare(limits.Elements[1], high) == 0)
            return;

        node.Elements["/Limits"] = new PdfArray(node.Owner, low, high);
    }

    /// <summary>
    /// The first and the last key at or below a node, as they are written there. Null if there is none.
    /// </summary>
    private static (PdfItem Low, PdfItem High)? LimitsOf(PdfDictionary node)
    {
        (PdfItem Low, PdfItem High)? limits = null;
        foreach (var (_, leaves, index) in Places(node, 0, []))
        {
            var key = leaves.Elements[index - 1];
            limits = limits is not var (low, high)
                ? (key, key)
                : (Compare(key, low) < 0 ? key : low, Compare(key, high) > 0 ? key : high);
        }

        return limits;
    }

    /// <summary>
    /// Orders two keys by their bytes in the file, which is how ISO 32000-1 7.9.6 sorts a tree. By
    /// text, an accented name written as UTF-16 would come before the ASCII names it is after.
    /// </summary>
    private static int Compare(PdfItem left, PdfItem right) => BytesOf(left).AsSpan().SequenceCompareTo(BytesOf(right));

    private static byte[] BytesOf(PdfItem key) =>
        PdfItemValues.TryGetBytes(key, out var bytes) ? bytes : PdfEncoders.RawEncoding.GetBytes(TextOf(key) ?? "");

    /// <summary>
    /// The text of a name written either as a string or as a name, without the slash a name
    /// carries, or null if the item is neither. Either may be indirect, as any object in a file
    /// is allowed to be.
    /// </summary>
    internal static string TextOf(PdfItem item)
    {
        if (PdfItemValues.TryGetText(item, allowName: false, out var text))
            return text;

        return PdfItemValues.TryGetName(item, out var name) ? PdfName.WithoutSolidus(name) : null;
    }
}
