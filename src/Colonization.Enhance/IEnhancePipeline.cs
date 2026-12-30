namespace Colonization.Enhance;

/// <summary>
/// A pack generator ("raster", "vector", …). Implementations are discovered by reflection (public, non-abstract,
/// parameterless constructor), so a new pipeline needs no change to the CLI.
/// </summary>
public interface IEnhancePipeline
{
    /// <summary>Routing name used in <see cref="AssetRouting"/> rules.</summary>
    string Name { get; }

    /// <summary>Additional assets this pipeline introduces beyond <see cref="AssetCatalog"/> (e.g. <c>ui:*</c> pieces).</summary>
    IEnumerable<AssetRef> ExtraAssets(EnhanceContext ctx);

    /// <summary>Generates pack files for <paramref name="assets"/> (already routed to this pipeline and filtered by --only)
    /// and records them in <see cref="EnhanceContext.Manifest"/>. Must be incremental: skip work whose inputs are unchanged
    /// unless <see cref="EnhanceContext.Force"/>.</summary>
    void Build(EnhanceContext ctx, IReadOnlyList<AssetRef> assets);
}
