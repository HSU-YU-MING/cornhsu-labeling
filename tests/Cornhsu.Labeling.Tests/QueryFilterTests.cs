using Cornhsu.Labeling.EntityFrameworkCore;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cornhsu.Labeling.Tests;

/// <summary>
/// 消費端自己設的查詢篩選器(例如軟刪除)碰到各個查詢時的行為。README「Limitations」的
/// 「Your query filters apply…」那一條就是這幾條測試,改了行為兩邊要一起改。
/// </summary>
public class QueryFilterTests
{
    private static async Task<(CustomDb<SoftDbContext> Db, SoftNote Visible, SoftNote Hidden, SoftNote HiddenUntagged)> SeedAsync()
    {
        var registry = new LabelRegistry().Labelable<SoftNote>(n => n.Title);
        var db = new CustomDb<SoftDbContext>(registry, (o, r) => new SoftDbContext(o, r));
        var visible = new SoftNote { Id = Guid.NewGuid(), Title = "看得到" };
        var hidden = new SoftNote { Id = Guid.NewGuid(), Title = "軟刪除" };
        var hiddenUntagged = new SoftNote { Id = Guid.NewGuid(), Title = "軟刪除、沒貼" };
        db.Context.AddRange(visible, hidden, hiddenUntagged);
        await db.Context.SaveChangesAsync();
        await db.Store.AttachAsync(visible, "論文");
        await db.Store.AttachAsync(hidden, "論文");
        hidden.Deleted = true;
        hiddenUntagged.Deleted = true;
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();
        return (db, visible, hidden, hiddenUntagged);
    }

    [Fact]
    public async Task 跨型別查詢_套用篩選器_濾掉的不在結果裡()
    {
        var (db, visible, _, _) = await SeedAsync();
        using var _db = db;

        var one = await db.Store.FindByLabelAsync("論文");
        var many = await db.Store.FindByLabelsAsync(new[] { "論文" }, LabelMatch.Any);

        one.Select(h => h.EntityId).Should().Equal(visible.Id);
        many.Select(h => h.EntityId).Should().Equal(visible.Id);
    }

    [Fact]
    public async Task 回傳IQueryable的查詢_套用篩選器_接IgnoreQueryFilters就看得到()
    {
        var (db, visible, hidden, hiddenUntagged) = await SeedAsync();
        using var _db = db;

        var byLabel = await db.Store.QueryByLabelAsync<SoftNote>("論文");
        var byLabels = await db.Store.QueryByLabelsAsync<SoftNote>(new[] { "論文" }, LabelMatch.All);
        var without = await db.Store.QueryWithoutLabelsAsync<SoftNote>(new[] { "論文" });

        (await byLabel.Select(n => n.Id).ToListAsync()).Should().Equal(visible.Id);
        (await byLabels.Select(n => n.Id).ToListAsync()).Should().Equal(visible.Id);
        (await without.Select(n => n.Id).ToListAsync()).Should().BeEmpty();

        (await byLabel.IgnoreQueryFilters().Select(n => n.Id).ToListAsync())
            .Should().BeEquivalentTo(new[] { visible.Id, hidden.Id });
        (await byLabels.IgnoreQueryFilters().Select(n => n.Id).ToListAsync())
            .Should().BeEquivalentTo(new[] { visible.Id, hidden.Id });
        (await without.IgnoreQueryFilters().Select(n => n.Id).ToListAsync())
            .Should().Equal(hiddenUntagged.Id);
    }

    [Fact]
    public async Task 使用次數_直接數連結_濾掉的實體也算()
    {
        var (db, _, _, _) = await SeedAsync();
        using var _db = db;
        var paper = (await db.Store.FindAsync("論文"))!;

        var counts = await db.Store.GetUsageCountsAsync();

        counts[paper.Id].Should().Be(2);
    }

    [Fact]
    public async Task 讀實體的標籤_傳進去的實體被濾掉也照樣讀得到()
    {
        var (db, _, hidden, _) = await SeedAsync();
        using var _db = db;

        var labels = await db.Store.GetLabelsOfManyAsync(new[] { hidden });

        labels[hidden].Select(l => l.Name).Should().Equal("論文");
    }
}
