namespace Cornhsu.Labeling;

/// <summary>
/// Optional capability of an <see cref="ILabelStore"/>: merging one label into another.
/// It is a separate interface so that adding it did not change <see cref="ILabelStore"/> or break other implementations of it.
/// Callers normally use <see cref="LabelStoreExtensions.MergeAsync"/>; the EF Core store implements this interface.
/// </summary>
public interface ILabelMerger
{
    /// <summary>
    /// Merges the source label into the target label, in one SaveChanges: every entity carrying the source ends up carrying the target,
    /// the source's children move under the target, and the source label is deleted. It all applies together or not at all.
    /// <list type="bullet">
    /// <item>An entity that carried only the source keeps the source link's <c>AttachedAt</c>; one that carried both keeps the target's link.</item>
    /// <item>Links are read straight from the link tables, so entities your own query filters hide (soft-deleted ones, say) are merged too.</item>
    /// <item>The target keeps its own name, color, icon and parent; nothing is copied over from the source.</item>
    /// <item>Rows of your own that reference the source through a foreign key (a single-choice category column, say), in the database or
    /// tracked by the context, make the merge throw <see cref="InvalidOperationException"/> before anything changes: point them at the target
    /// and save, then merge. A 1:1 companion table keyed on the label's Id is not such a row; it is handled by its delete behavior,
    /// as with <see cref="ILabelStore.DeleteAsync"/>.</item>
    /// </list>
    /// </summary>
    /// <param name="sourceId">The label to merge away; it is deleted.</param>
    /// <param name="targetId">The label to keep.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="ArgumentException">The two Ids are the same.</exception>
    /// <exception cref="InvalidOperationException">
    /// A label does not exist, the target is a descendant of the source, or rows of your own still reference the source.
    /// </exception>
    Task MergeAsync(Guid sourceId, Guid targetId, CancellationToken ct = default);
}
