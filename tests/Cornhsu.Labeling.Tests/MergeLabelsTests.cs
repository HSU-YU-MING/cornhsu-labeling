using System.Reflection;
using Cornhsu.Labeling.EntityFrameworkCore;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Cornhsu.Labeling.Tests;

/// <summary>有軟刪除篩選器的可標記型別。</summary>
public class SoftNote : ILabelable<Guid>
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public bool Deleted { get; set; }
}

/// <summary>以標籤 Id 為主鍵的 1:1 伴生表(README「Extending Label」的形狀)。</summary>
public class LabelExtra
{
    public Guid LabelId { get; set; }
    public string Kind { get; set; } = "";
}

public class SoftDbContext : DbContext
{
    private readonly LabelRegistry _registry;

    public SoftDbContext(DbContextOptions<SoftDbContext> options, LabelRegistry registry)
        : base(options) => _registry = registry;

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.ApplyLabelModel(_registry);
        b.Entity<SoftNote>().HasQueryFilter(n => !n.Deleted);
        b.Entity<LabelExtra>(e =>
        {
            e.HasKey(x => x.LabelId);
            e.HasOne<Label>().WithOne().HasForeignKey<LabelExtra>(x => x.LabelId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>
/// MergeAsync:把來源標籤併進目標標籤,一次存檔。連結改貼目標(只貼來源的沿用原本的 AttachedAt,兩個都貼的留目標的),
/// 子標籤搬到目標底下,來源刪掉;目標是來源的子孫、或消費端自己的資料還指著來源時擋下,什麼都不動。
/// </summary>
public class MergeLabelsTests
{
    private static readonly DateTimeOffset LongAgo = new(2020, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = new(2023, 6, 7, 8, 9, 10, TimeSpan.Zero);

    private static async Task SetAttachedAtAsync(TestDb db, Guid labelId, Guid noteId, DateTimeOffset when)
    {
        using var other = db.CreateSecondContext();
        var link = await other.Set<LabelLink<TestNote, Guid>>().SingleAsync(l => l.LabelId == labelId && l.EntityId == noteId);
        link.AttachedAt = when;
        await other.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();   // 主 context 手上的連結還是舊值;store 以追蹤器為準,不清掉會用到舊值
    }

    private static async Task<List<LabelLink<TestNote, Guid>>> StoredNoteLinksAsync(TestDb db)
    {
        using var other = db.CreateSecondContext();
        return await other.Set<LabelLink<TestNote, Guid>>().AsNoTracking().ToListAsync();
    }

    private static async Task<List<Label>> StoredLabelsAsync(TestDb db)
    {
        using var other = db.CreateSecondContext();
        return await other.Set<Label>().AsNoTracking().ToListAsync();
    }

    // ---- 連結 ----

    [Fact]
    public async Task 只貼來源的實體_改貼目標_沿用原本的AttachedAt()
    {
        using var db = new TestDb();
        var note = await db.AddNoteAsync();
        await db.Store.AttachAsync(note, "前端");
        var source = (await db.Store.FindAsync("前端"))!;
        var target = await db.Store.CreateAsync("前端開發");
        await SetAttachedAtAsync(db, source.Id, note.Id, LongAgo);

        await db.Store.MergeAsync(sourceId: source.Id, targetId: target.Id);

        var link = (await StoredNoteLinksAsync(db)).Should().ContainSingle().Subject;
        link.LabelId.Should().Be(target.Id);
        link.AttachedAt.Should().Be(LongAgo, "合併不是重新貼標");
    }

    [Fact]
    public async Task 兩個都貼的實體_留目標原本的連結與時間()
    {
        using var db = new TestDb();
        var note = await db.AddNoteAsync();
        await db.Store.AttachAsync(note, "前端", "前端開發");
        var source = (await db.Store.FindAsync("前端"))!;
        var target = (await db.Store.FindAsync("前端開發"))!;
        await SetAttachedAtAsync(db, source.Id, note.Id, LongAgo);
        await SetAttachedAtAsync(db, target.Id, note.Id, Later);

        await db.Store.MergeAsync(source.Id, target.Id);

        var link = (await StoredNoteLinksAsync(db)).Should().ContainSingle().Subject;
        link.LabelId.Should().Be(target.Id);
        link.AttachedAt.Should().Be(Later);
    }

    [Fact]
    public async Task 來源被刪掉_目標與別的標籤不受影響()
    {
        using var db = new TestDb();
        var note = await db.AddNoteAsync();
        await db.Store.AttachAsync(note, "前端", "急件");
        var source = (await db.Store.FindAsync("前端"))!;
        var target = await db.Store.CreateAsync("前端開發");

        await db.Store.MergeAsync(source.Id, target.Id);

        (await StoredLabelsAsync(db)).Select(l => l.Name).Should().BeEquivalentTo("前端開發", "急件");
        (await db.Store.GetLabelsOfAsync(note)).Select(l => l.Name).Should().BeEquivalentTo("前端開發", "急件");
        (await db.Store.FindAsync("前端")).Should().BeNull();
    }

    [Fact]
    public async Task 每個註冊型別的連結都搬_含int與string主鍵()
    {
        using var db = new TestDb(r => r.Labelable<TestNote>(n => n.Title).Labelable<TestTodo>(t => t.Content).Labelable<TestTag>(t => t.Name));
        var note = await db.AddNoteAsync();
        var todo = await db.AddTodoAsync();
        var tag = new TestTag { Id = "abc", Name = "t" };
        db.Context.Set<TestTag>().Add(tag);
        await db.Context.SaveChangesAsync();
        await db.Store.AttachAsync(note, "前端");
        await db.Store.AttachAsync(todo, "前端");
        await db.Store.AttachAsync(tag, "前端", "前端開發");
        var source = (await db.Store.FindAsync("前端"))!;
        var target = (await db.Store.FindAsync("前端開發"))!;

        await db.Store.MergeAsync(source.Id, target.Id);

        (await db.Store.FindByLabelAsync("前端開發")).Should().HaveCount(3);
        (await db.Store.GetUsageCountsAsync()).Should().ContainSingle().Which.Should().Be(new KeyValuePair<Guid, int>(target.Id, 3));
    }

    [Fact]
    public async Task 沒有任何連結的來源_一樣併掉()
    {
        using var db = new TestDb();
        var source = await db.Store.CreateAsync("前端");
        var target = await db.Store.CreateAsync("前端開發");

        await db.Store.MergeAsync(source.Id, target.Id);

        (await StoredLabelsAsync(db)).Should().ContainSingle().Which.Id.Should().Be(target.Id);
    }

    [Fact]
    public async Task 查詢篩選器濾掉的實體_連結一樣搬()
    {
        var registry = new LabelRegistry().Labelable<SoftNote>(n => n.Title);
        using var db = new CustomDb<SoftDbContext>(registry, (o, r) => new SoftDbContext(o, r));
        var hidden = new SoftNote { Id = Guid.NewGuid(), Title = "已刪" };
        db.Context.Add(hidden);
        await db.Context.SaveChangesAsync();
        await db.Store.AttachAsync(hidden, "前端");
        hidden.Deleted = true;
        await db.Context.SaveChangesAsync();
        var source = (await db.Store.FindAsync("前端"))!;
        var target = await db.Store.CreateAsync("前端開發");

        await db.Store.MergeAsync(source.Id, target.Id);

        using var check = db.CreateSecondContext();
        var link = await check.Set<LabelLink<SoftNote, Guid>>().AsNoTracking().SingleAsync();
        link.LabelId.Should().Be(target.Id, "還原軟刪除之後,它應該貼著合併後的標籤");
    }

    // ---- 追蹤器裡還沒存的 ----

    [Fact]
    public async Task 以實際生效的連結為準_還沒存的增刪也算()
    {
        using var db = new TestDb();
        var detached = await db.AddNoteAsync("撕掉了還沒存");
        var added = await db.AddNoteAsync("貼了還沒存");
        var swapped = await db.AddNoteAsync("撕掉目標還沒存");
        await db.Store.AttachAsync(detached, "前端");
        await db.Store.AttachAsync(swapped, "前端", "前端開發");
        var source = (await db.Store.FindAsync("前端"))!;
        var target = (await db.Store.FindAsync("前端開發"))!;
        await SetAttachedAtAsync(db, source.Id, swapped.Id, LongAgo);
        db.Context.ChangeTracker.Clear();

        var links = db.Context.Set<LabelLink<TestNote, Guid>>();
        links.Remove(await links.SingleAsync(l => l.EntityId == detached.Id));
        links.Add(new LabelLink<TestNote, Guid> { LabelId = source.Id, EntityId = added.Id, AttachedAt = LongAgo });
        links.Remove(await links.SingleAsync(l => l.EntityId == swapped.Id && l.LabelId == target.Id));

        await db.Store.MergeAsync(source.Id, target.Id);

        var stored = await StoredNoteLinksAsync(db);
        stored.Should().OnlyContain(l => l.LabelId == target.Id);
        stored.Select(l => l.EntityId).Should().BeEquivalentTo(new[] { added.Id, swapped.Id });
        stored.Single(l => l.EntityId == swapped.Id).AttachedAt.Should().Be(LongAgo, "實際貼著的是來源,沿用來源的時間");
    }

    // ---- 階層 ----

    [Fact]
    public async Task 子標籤搬到目標底下_孫標籤跟著子標籤走_戳記輪換()
    {
        using var db = new TestDb();
        var source = await db.Store.CreateAsync("前端");
        var target = await db.Store.CreateAsync("前端開發");
        var child = await db.Store.CreateAsync("React", parentId: source.Id);
        var grandchild = await db.Store.CreateAsync("Hooks", parentId: child.Id);
        var childStamp = child.ConcurrencyStamp;
        var targetStamp = target.ConcurrencyStamp;

        await db.Store.MergeAsync(source.Id, target.Id);

        var stored = (await StoredLabelsAsync(db)).ToDictionary(l => l.Id);
        stored[child.Id].ParentId.Should().Be(target.Id);
        stored[grandchild.Id].ParentId.Should().Be(child.Id);
        stored[child.Id].ConcurrencyStamp.Should().NotBe(childStamp);
        stored[target.Id].ConcurrencyStamp.Should().NotBe(targetStamp);
    }

    [Fact]
    public async Task 子標籤併進父標籤_可以()
    {
        using var db = new TestDb();
        var parent = await db.Store.CreateAsync("前端");
        var child = await db.Store.CreateAsync("前端開發", parentId: parent.Id);
        var note = await db.AddNoteAsync();
        await db.Store.AttachAsync(note, "前端開發");

        await db.Store.MergeAsync(sourceId: child.Id, targetId: parent.Id);

        (await db.Store.GetLabelsOfAsync(note)).Should().ContainSingle().Which.Id.Should().Be(parent.Id);
    }

    [Fact]
    public async Task 目標保留自己的名稱顏色圖示與父標籤()
    {
        using var db = new TestDb();
        var root = await db.Store.CreateAsync("工作");
        var source = await db.Store.CreateAsync("前端", color: "#111111", icon: "a");
        var target = await db.Store.CreateAsync("前端開發", color: "#222222", icon: "b", parentId: root.Id);

        await db.Store.MergeAsync(source.Id, target.Id);

        var kept = (await StoredLabelsAsync(db)).Single(l => l.Id == target.Id);
        kept.Name.Should().Be("前端開發");
        kept.Color.Should().Be("#222222");
        kept.Icon.Should().Be("b");
        kept.ParentId.Should().Be(root.Id);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task 目標是來源的子孫_拋例外_什麼都沒動(int depth)
    {
        using var db = new TestDb();
        var source = await db.Store.CreateAsync("前端");
        var target = await db.Store.CreateAsync("中間", parentId: source.Id);
        if (depth == 2)
            target = await db.Store.CreateAsync("最底", parentId: target.Id);
        var note = await db.AddNoteAsync();
        await db.Store.AttachAsync(note, "前端");

        var act = () => db.Store.MergeAsync(source.Id, target.Id);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*descendant*move*out first*");
        (await StoredLabelsAsync(db)).Should().HaveCount(depth + 1);
        (await db.Store.GetLabelsOfAsync(note)).Should().ContainSingle().Which.Id.Should().Be(source.Id);
        db.Context.ChangeTracker.HasChanges().Should().BeFalse();
    }

    // ---- 參數 ----

    [Fact]
    public async Task 同一個Id_拋ArgumentException()
    {
        using var db = new TestDb();
        var label = await db.Store.CreateAsync("前端");

        var act = () => db.Store.MergeAsync(label.Id, label.Id);

        await act.Should().ThrowAsync<ArgumentException>();
        (await db.Store.FindAsync("前端")).Should().NotBeNull();
    }

    [Fact]
    public async Task 標籤不存在_拋InvalidOperationException()
    {
        using var db = new TestDb();
        var label = await db.Store.CreateAsync("前端");
        var missing = Guid.NewGuid();

        (await ((Func<Task>)(() => db.Store.MergeAsync(missing, label.Id))).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage($"*{missing}*not found*");
        (await ((Func<Task>)(() => db.Store.MergeAsync(label.Id, missing))).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage($"*{missing}*not found*");
        (await db.Store.FindAsync("前端")).Should().NotBeNull();
    }

    // ---- 消費端自己的外鍵 ----

    private static async Task<(CustomDb<ExoticDbContext> Db, Label Source, Label Target, TestTag Tag, ShadowRef Shadow, CompositeRef Composite, Holder Holder)>
        CreateReferencedAsync()
    {
        var registry = new LabelRegistry().Labelable<TestTag>().Labelable<TestTodo>(t => t.Content);
        var db = new CustomDb<ExoticDbContext>(registry, (o, r) => new ExoticDbContext(o, r));
        var source = await db.Store.CreateAsync("前端");
        var target = await db.Store.CreateAsync("前端開發");
        var shadow = new ShadowRef();
        var composite = new CompositeRef { Code = "k", Seq = 1, LabelId = source.Id };
        var holder = new Holder { Id = Guid.NewGuid(), Meta = new HolderMeta { LabelId = source.Id, Note = "n" } };
        var tag = new TestTag { Id = "tag-1" };
        db.Context.AddRange(shadow, composite, holder, tag);
        db.Context.Entry(shadow).Property("LabelId").CurrentValue = source.Id;
        await db.Context.SaveChangesAsync();
        await db.Store.AttachAsync(tag, "前端");
        return (db, source, target, tag, shadow, composite, holder);
    }

    [Fact]
    public async Task 消費端的外鍵還指著來源_擋下並列出每一處_什麼都沒動()
    {
        var x = await CreateReferencedAsync();
        using var _ = x.Db;

        var act = () => x.Db.Store.MergeAsync(x.Source.Id, x.Target.Id);

        var thrown = await act.Should().ThrowAsync<InvalidOperationException>();
        thrown.WithMessage("*前端*still reference it*save, then merge*");
        thrown.Which.Message.Should().Contain(nameof(ShadowRef)).And.Contain(nameof(CompositeRef)).And.Contain(nameof(HolderMeta));
        x.Db.Context.ChangeTracker.HasChanges().Should().BeFalse();
        (await x.Db.Store.GetLabelsOfAsync(x.Tag)).Should().ContainSingle().Which.Id.Should().Be(x.Source.Id);
        (await x.Db.Store.FindAsync("前端")).Should().NotBeNull();
        x.Composite.LabelId.Should().Be(x.Source.Id, "分類不能默默變成空的");
    }

    [Fact]
    public async Task 消費端先把外鍵改指目標並存檔_就能合併()
    {
        var x = await CreateReferencedAsync();
        using var _ = x.Db;
        x.Db.Context.Entry(x.Shadow).Property("LabelId").CurrentValue = x.Target.Id;
        x.Composite.LabelId = x.Target.Id;
        x.Holder.Meta.LabelId = x.Target.Id;
        await x.Db.Context.SaveChangesAsync();

        await x.Db.Store.MergeAsync(x.Source.Id, x.Target.Id);

        (await x.Db.Store.GetLabelsOfAsync(x.Tag)).Should().ContainSingle().Which.Id.Should().Be(x.Target.Id);
        using var check = x.Db.CreateSecondContext();
        (await check.Set<CompositeRef>().AsNoTracking().SingleAsync()).LabelId.Should().Be(x.Target.Id);
    }

    [Fact]
    public async Task 改指目標卻還沒存_資料庫裡仍指著來源_一樣擋下()
    {
        var x = await CreateReferencedAsync();
        using var _ = x.Db;
        x.Db.Context.Entry(x.Shadow).Property("LabelId").CurrentValue = x.Target.Id;
        x.Composite.LabelId = x.Target.Id;
        x.Holder.Meta.LabelId = x.Target.Id;

        var act = () => x.Db.Store.MergeAsync(x.Source.Id, x.Target.Id);

        await act.Should().ThrowAsync<InvalidOperationException>();
        x.Composite.LabelId.Should().Be(x.Target.Id, "消費端自己的未存修改不能被動到");
    }

    [Fact]
    public async Task 追蹤器裡還沒存的新資料指著來源_也擋下()
    {
        var registry = new LabelRegistry().Labelable<TestTag>();
        using var db = new CustomDb<ExoticDbContext>(registry, (o, r) => new ExoticDbContext(o, r));
        var source = await db.Store.CreateAsync("前端");
        var target = await db.Store.CreateAsync("前端開發");
        db.Context.Add(new CompositeRef { Code = "new", Seq = 1, LabelId = source.Id });

        var act = () => db.Store.MergeAsync(source.Id, target.Id);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage($"*{nameof(CompositeRef)}*0 saved, 1 tracked*");
    }

    [Fact]
    public async Task 以標籤Id為主鍵的伴生表不算_跟著來源依刪除行為處理()
    {
        var registry = new LabelRegistry().Labelable<SoftNote>(n => n.Title);
        using var db = new CustomDb<SoftDbContext>(registry, (o, r) => new SoftDbContext(o, r));
        var source = await db.Store.CreateAsync("前端");
        var target = await db.Store.CreateAsync("前端開發");
        db.Context.AddRange(new LabelExtra { LabelId = source.Id, Kind = "s" }, new LabelExtra { LabelId = target.Id, Kind = "t" });
        await db.Context.SaveChangesAsync();

        await db.Store.MergeAsync(source.Id, target.Id);

        using var check = db.CreateSecondContext();
        (await check.Set<LabelExtra>().AsNoTracking().ToListAsync()).Should().ContainSingle().Which.Kind.Should().Be("t");
    }

    // ---- 失敗與並發 ----

    [Fact]
    public async Task 存檔失敗_追蹤器全部還原_重試成功()
    {
        using var db = new TestDb(interceptors: new FailOnceWhenDeletingLabel());
        var note = await db.AddNoteAsync();
        var both = await db.AddNoteAsync("both");
        await db.Store.AttachAsync(note, "前端");
        await db.Store.AttachAsync(both, "前端", "前端開發");
        var source = (await db.Store.FindAsync("前端"))!;
        var target = (await db.Store.FindAsync("前端開發"))!;
        var child = await db.Store.CreateAsync("React", parentId: source.Id);
        var targetStamp = target.ConcurrencyStamp;
        var childStamp = child.ConcurrencyStamp;

        var act = () => db.Store.MergeAsync(source.Id, target.Id);
        await act.Should().ThrowAsync<DbUpdateException>();

        db.Context.ChangeTracker.HasChanges().Should().BeFalse("失敗時撤掉 store 自己的變更,不會在下一次存檔落地");
        db.Context.Entry(source).State.Should().Be(EntityState.Unchanged);
        child.ParentId.Should().Be(source.Id);
        child.ConcurrencyStamp.Should().Be(childStamp);
        target.ConcurrencyStamp.Should().Be(targetStamp);
        (await db.Store.GetLabelsOfAsync(note)).Should().ContainSingle().Which.Id.Should().Be(source.Id);

        await db.Store.MergeAsync(source.Id, target.Id);

        (await StoredNoteLinksAsync(db)).Should().HaveCount(2).And.OnlyContain(l => l.LabelId == target.Id);
        (await StoredLabelsAsync(db)).Single(l => l.Id == child.Id).ParentId.Should().Be(target.Id);
    }

    [Fact]
    public async Task 兩邊同時互相合併_後存的那一邊失敗_不會兩個標籤一起消失()
    {
        using var db = new TestDb();
        var note = await db.AddNoteAsync();
        await db.Store.AttachAsync(note, "A");
        var a = (await db.Store.FindAsync("A"))!;
        var b = await db.Store.CreateAsync("B");
        using var other = db.CreateSecondContext();
        var otherStore = LabelStoreFactory.Create(other, db.Registry);
        await other.Set<Label>().LoadAsync();   // 另一邊先讀進來:手上是舊戳記

        await db.Store.MergeAsync(a.Id, b.Id);
        var act = () => otherStore.MergeAsync(b.Id, a.Id);

        await act.Should().ThrowAsync<DbUpdateException>();
        (await StoredLabelsAsync(db)).Should().ContainSingle().Which.Id.Should().Be(b.Id);
        (await StoredNoteLinksAsync(db)).Should().ContainSingle().Which.LabelId.Should().Be(b.Id);
    }

    [Fact]
    public async Task 一次存檔_不會先搬一半()
    {
        var counter = new SaveCounter();
        using var db = new TestDb(interceptors: counter);
        var note = await db.AddNoteAsync();
        await db.Store.AttachAsync(note, "前端");
        var source = (await db.Store.FindAsync("前端"))!;
        var target = await db.Store.CreateAsync("前端開發");
        await db.Store.CreateAsync("React", parentId: source.Id);
        counter.Count = 0;

        await db.Store.MergeAsync(source.Id, target.Id);

        counter.Count.Should().Be(1);
    }

    // ---- 凍結的介面 ----

    [Fact]
    public async Task 其他ILabelStore實作_呼叫時拋NotSupported()
    {
        var other = DispatchProxy.Create<ILabelStore, ReplaceLabelsTests.UnimplementedStore>();

        var act = () => other.MergeAsync(Guid.NewGuid(), Guid.NewGuid());

        (await act.Should().ThrowAsync<NotSupportedException>()).WithMessage($"*{nameof(ILabelMerger)}*");
    }

    [Fact]
    public void ILabelStore本身沒有這個成員()
    {
        typeof(ILabelStore).GetMethods().Should().NotContain(m => m.Name == nameof(ILabelMerger.MergeAsync));
    }

    private sealed class FailOnceWhenDeletingLabel : SaveChangesInterceptor
    {
        private bool _fired;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_fired && eventData.Context!.ChangeTracker.Entries<Label>().Any(e => e.State == EntityState.Deleted))
            {
                _fired = true;
                throw new DbUpdateException("模擬的寫入失敗");
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class SaveCounter : SaveChangesInterceptor
    {
        public int Count { get; set; }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }
}
