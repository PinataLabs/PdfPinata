using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using SkiaSharp;

namespace PdfPinata.Rendering.Skia.Tests.Helpers;

/// <summary>
/// Renders a saved PDF in a second copy of PdfPinata and this package, loaded beside the first,
/// whose <c>GlobalFontSettings.FontResolver</c> is an <c>InMemoryFontResolver</c> serving
/// Liberation Sans as Arial and nothing else.
/// </summary>
/// <remarks>
/// This process sets no resolver, so that a page that reaches for one says so with the seam's own
/// exception. A page drawing a standard 14 font needs one, and the resolver is set once a process,
/// so those pages are rendered in a copy of the library that has one. SkiaSharp is shared between
/// the two, so the bitmap comes back as this process's own type.
/// </remarks>
internal static class WithFontResolver
{
    private static readonly Lazy<Library> Loaded = new(() => new Library());

    /// <summary>The first page at <paramref name="scale"/>, as <c>ToSKBitmap</c> draws it.</summary>
    public static SKBitmap Render(byte[] pdf, double scale) => (SKBitmap)Loaded.Value.Render(pdf, scale, "ToSKBitmap", null);

    /// <summary>What rendering the first page reports, each as its diagnostic's own text.</summary>
    public static string[] Diagnostics(byte[] pdf)
    {
        using var bitmap = new SKBitmap(1, 1);
        using var canvas = new SKCanvas(bitmap);
        var result = Loaded.Value.Render(pdf, 1, "Render", canvas);
        var diagnostics = (IEnumerable)result.GetType().GetProperty("Diagnostics")!.GetValue(result)!;
        return diagnostics.Cast<object>().Select(diagnostic => diagnostic.ToString()).ToArray();
    }

    private sealed class Library : AssemblyLoadContext
    {
        private readonly Assembly _core;
        private readonly Assembly _skia;

        public Library() : base("PdfPinata with a font resolver")
        {
            _core = LoadFromAssemblyName(new AssemblyName("PdfPinata"));
            _skia = LoadFromAssemblyName(new AssemblyName("PdfPinata.Rendering.Skia"));

            var resolverType = _core.GetType("PdfPinata.Utils.InMemoryFontResolver", true)!;
            var resolver = Activator.CreateInstance(resolverType)!;
            resolverType.GetProperty("NullIfFontNotFound")!.SetValue(resolver, true);
            foreach (var style in new[] { "Regular", "Bold", "Italic", "BoldItalic" })
                resolverType.GetMethod("AddFont", [typeof(byte[])])!.Invoke(resolver, [Asset($"LiberationSans-{style}.ttf")]);
            resolverType.GetMethod("AddAlias")!.Invoke(resolver, ["Arial", "Liberation Sans"]);
            resolverType.GetMethod("AddAlias")!.Invoke(resolver, ["MS Mincho", "Liberation Sans"]);
            _core.GetType("PdfPinata.Fonts.GlobalFontSettings", true)!.GetProperty("FontResolver")!.SetValue(null, resolver);

            var fallback = Activator.CreateInstance(_core.GetType("PdfPinata.Fonts.FontFallbackList", true)!, [new[] { "Liberation Sans" }]);
            _core.GetType("PdfPinata.Fonts.GlobalFontSettings", true)!.GetProperty("FontFallback")!.SetValue(null, fallback);
        }

        protected override Assembly Load(AssemblyName name) =>
            name.Name is "PdfPinata" or "PdfPinata.Rendering.Skia"
                ? LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, name.Name + ".dll"))
                : null;

        /// <summary>Calls one of <c>SkiaPageRendering</c>'s methods on the first page, with a canvas where it takes one.</summary>
        public object Render(byte[] pdf, double scale, string method, SKCanvas canvas)
        {
            var mode = _core.GetType("PdfPinata.Pdf.IO.PdfDocumentOpenMode", true)!;
            var document = _core.GetType("PdfPinata.Pdf.IO.PdfReader", true)!.GetMethod("Open", [typeof(Stream), mode])!
                .Invoke(null, [new MemoryStream(pdf), Enum.Parse(mode, "Modify")])!;
            var pages = document.GetType().GetProperty("Pages")!.GetValue(document)!;
            var page = pages.GetType().GetProperty("Item", [typeof(int)])!.GetValue(pages, [0])!;

            var optionsType = _skia.GetType("PdfPinata.Rendering.Skia.PageRenderOptions", true)!;
            var options = Activator.CreateInstance(optionsType)!;
            optionsType.GetProperty("Scale")!.SetValue(options, scale);

            var rendering = _skia.GetType("PdfPinata.Rendering.Skia.SkiaPageRendering", true)!;
            try
            {
                return canvas == null
                    ? rendering.GetMethod(method, [page.GetType(), optionsType])!.Invoke(null, [page, options])!
                    : rendering.GetMethod(method, [page.GetType(), typeof(SKCanvas), optionsType])!.Invoke(null, [page, canvas, options])!;
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        private static byte[] Asset(string name)
        {
            using var stream = typeof(WithFontResolver).Assembly.GetManifestResourceStream("Assets/" + name)
                               ?? throw new InvalidOperationException("No embedded asset " + name + ".");
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }
}
