using System.Runtime.CompilerServices;
using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine.Rendering;

/// <summary>
/// Identity of an original image: the HD pack key (docs/ENHANCED.md, e.g. <c>sheet:Terrain.ss/12</c>, <c>pik:Colony</c>,
/// <c>ui:toolicon/1/4</c>) and the archive file whose default palette the pack entry is baked with.
/// </summary>
public sealed record AssetTag(string Key, string SourceFile);

/// <summary>
/// Side table that tags the <see cref="IndexedImage"/> instances loaded by <see cref="GameAssets"/> with their pack key,
/// without changing the image types or their pixels. Images without a tag (composited buffers, generated images)
/// are recorded as raw indexed bitmaps.
/// </summary>
public static class AssetTags
{
    private static readonly ConditionalWeakTable<IndexedImage, AssetTag> Tags = new();

    public static void Tag(IndexedImage image, string key, string sourceFile) => Tags.AddOrUpdate(image, new AssetTag(key, sourceFile));

    public static AssetTag? Get(IndexedImage image) => Tags.TryGetValue(image, out var t) ? t : null;

    private static readonly ConditionalWeakTable<IndexedImage, object> SmoothImages = new();

    /// <summary>
    /// Marks a generated (untagged) image whose content is smooth, e.g. the blurred, ordered-dithered widescreen
    /// backdrop: Enhanced renderers de-dither and interpolate it instead of scaling its pixels sharply.
    /// </summary>
    public static void MarkSmooth(IndexedImage image) => SmoothImages.AddOrUpdate(image, SmoothImages);

    public static bool IsSmooth(IndexedImage image) => SmoothImages.TryGetValue(image, out _);

    public static void TagSheet(SpriteSheet sheet, string fileName)
    {
        for (int i = 0; i < sheet.Frames.Count; i++) Tag(sheet.Frames[i].Image, $"sheet:{fileName}/{i}", fileName);
    }
}
