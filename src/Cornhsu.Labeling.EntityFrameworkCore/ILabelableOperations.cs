using Microsoft.EntityFrameworkCore;

namespace Cornhsu.Labeling.EntityFrameworkCore;

/// <summary>
/// 描述子的內部管線:建表配置與所有針對連結表的操作。
/// 刻意不公開——公開後每個成員都是終身 API 承諾,而這些簽名純屬實作細節。
/// </summary>
internal interface ILabelableOperations : ILabelableDescriptor
{
    /// <summary>把這個型別的 LabelLink_* 表配置到 model 上。</summary>
    void ConfigureModel(ModelBuilder builder, LabelRegistry registry);

    /// <summary>
    /// 跨型別查詢時,撈出這個型別命中的實體。
    /// 每個群組代表一個名稱解析出的標籤 Id(含子孫);
    /// <see cref="LabelMatch.All"/> 表示每個群組都至少要命中一個標籤。
    /// </summary>
    Task<IReadOnlyList<LabelHit>> QueryHitsAsync(
        DbContext db, IReadOnlyList<IReadOnlyCollection<Guid>> labelIdGroups, LabelMatch match, CancellationToken ct);

    /// <summary>統計這個型別對每個標籤的使用次數。</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountUsageAsync(DbContext db, CancellationToken ct);

    /// <summary>
    /// 讓實體與這些標籤之間都有生效的連結(冪等;不呼叫 SaveChanges):沒有的補上,追蹤器裡正等著刪除的取消刪除。
    /// 動過的項目記進 <paramref name="undo"/>。
    /// </summary>
    Task AddMissingLinksAsync(DbContext db, ILabelable entity, IReadOnlyList<Label> labels, TrackerSnapshot undo, CancellationToken ct);

    /// <summary>批次版:語意同 <see cref="AddMissingLinksAsync"/>,既有連結一次查詢,追蹤器裡還沒存的也算在內。動過的項目記進 <paramref name="undo"/>。</summary>
    Task AddMissingLinksManyAsync(DbContext db, IReadOnlyList<ILabelable> entities, IReadOnlyList<Label> labels, TrackerSnapshot undo, CancellationToken ct);

    /// <summary>
    /// 合併標籤時搬這個型別的連結(不呼叫 SaveChanges):只貼來源的實體改貼目標、沿用來源連結的 AttachedAt;
    /// 兩個都貼的留目標的連結;來源的連結全部標成刪除。以實際生效的狀態為準(追蹤器裡還沒存的增刪也算)。
    /// 直接讀連結表、不經實體,所以消費端查詢篩選器濾掉的實體也會搬。動過的項目記進 <paramref name="undo"/>。
    /// 回傳改貼到目標的實體數。
    /// </summary>
    Task<int> MoveLinksAsync(DbContext db, Guid sourceId, Guid targetId, TrackerSnapshot undo, CancellationToken ct);

    /// <summary>移除實體與指定標籤之間的連結(不呼叫 SaveChanges)。移除前的狀態記進 <paramref name="undo"/>。</summary>
    Task RemoveLinksAsync(DbContext db, ILabelable entity, IReadOnlyCollection<Guid> labelIds, TrackerSnapshot undo, CancellationToken ct);

    /// <summary>
    /// 實體目前實際生效的連結指向哪些標籤:資料庫裡的,加上追蹤器裡還沒存的新增,扣掉還沒存的刪除。
    /// 只讀不改追蹤器。
    /// </summary>
    Task<HashSet<Guid>> GetEffectiveLinkLabelIdsAsync(DbContext db, ILabelable entity, CancellationToken ct);

    /// <summary>
    /// 建立「沒貼這些標籤」的實體查詢。沒有任何連結的實體也算。
    /// 實際回傳 <c>IQueryable&lt;TEntity&gt;</c>。只組查詢、不查資料庫。
    /// </summary>
    IQueryable CreateQueryWithoutLabels(DbContext db, IReadOnlyList<IReadOnlyCollection<Guid>> labelIdGroups);

    /// <summary>取得實體目前貼著的所有標籤。</summary>
    Task<IReadOnlyList<Label>> GetLabelsAsync(DbContext db, ILabelable entity, CancellationToken ct);

    /// <summary>
    /// 批次取得多個實體各自的標籤(一次查詢)。
    /// 回傳字典以傳入的實體實例為鍵(參考相等),每個實體都有對應項目。
    /// </summary>
    Task<IReadOnlyDictionary<ILabelable, IReadOnlyList<Label>>> GetLabelsManyAsync(
        DbContext db, IReadOnlyList<ILabelable> entities, CancellationToken ct);

    /// <summary>建立「貼著指定標籤的實體」查詢;群組語意同 <see cref="QueryHitsAsync"/>。
    /// 實際回傳 <c>IQueryable&lt;TEntity&gt;</c>。All 的群組很多時會先查一次資料庫,所以是非同步的。</summary>
    Task<IQueryable> CreateQueryByLabelsAsync(
        DbContext db, IReadOnlyList<IReadOnlyCollection<Guid>> labelIdGroups, LabelMatch match, CancellationToken ct);
}
