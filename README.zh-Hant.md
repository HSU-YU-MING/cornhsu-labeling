# Cornhsu.Labeling

[![NuGet](https://img.shields.io/nuget/v/Cornhsu.Labeling.svg?label=Cornhsu.Labeling)](https://www.nuget.org/packages/Cornhsu.Labeling)
[![NuGet](https://img.shields.io/nuget/v/Cornhsu.Labeling.EntityFrameworkCore.svg?label=Cornhsu.Labeling.EntityFrameworkCore)](https://www.nuget.org/packages/Cornhsu.Labeling.EntityFrameworkCore)
[![Downloads](https://img.shields.io/nuget/dt/Cornhsu.Labeling.EntityFrameworkCore.svg)](https://www.nuget.org/packages/Cornhsu.Labeling.EntityFrameworkCore)
[![CI](https://github.com/HSU-YU-MING/cornhsu-labeling/actions/workflows/ci.yml/badge.svg)](https://github.com/HSU-YU-MING/cornhsu-labeling/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

**[作品介紹與開發故事](https://cornhsu.com/cornhsu-labeling) · [NuGet](https://www.nuget.org/packages/Cornhsu.Labeling.EntityFrameworkCore) · [English](README.md) · MIT**

給 EF Core 的多型標籤系統。**同一個標籤,貼在任何型別上**——而且每條連結都有真外鍵。
如果你在找 EF Core 的多型標籤(polymorphic tagging)、多型關聯(polymorphic association),或 Rails `acts_as_taggable` 的對應做法,就是這個。
它跟 EF Core 的 `TagWith()` 無關,那個只是在產生的 SQL 裡加註解。

測試涵蓋 SQLite / SQL Server / PostgreSQL × EF Core 8,以及 SQLite × EF Core 9 / 10;
已在真實產品([QuillNest](https://cornhsu.com/quillnest))的正式資料上驗證。

## 架構一覽

```mermaid
flowchart LR
    subgraph app["你的應用程式"]
        direction TB
        note["Note : ILabelable&lt;Guid&gt;"]
        todo["TodoItem : ILabelable&lt;int&gt;"]
        reg["LabelRegistry<br/>r.Labelable&lt;T&gt;()<br/>主鍵型別自動推斷"]
    end

    subgraph pkg["Cornhsu.Labeling"]
        direction TB
        store["ILabelStore<br/>CRUD・貼/撕標・跨型別查詢<br/>批次讀寫・AND/OR・階層"]
        analyzer["Roslyn Analyzer<br/>未註冊 → 編譯期警告"]
    end

    subgraph db["資料庫(SQLite / SQL Server / PostgreSQL)"]
        direction TB
        label[("Label<br/>名稱唯一・階層・並發戳記")]
        link1[("LabelLink_Note<br/>真外鍵・cascade")]
        link2[("LabelLink_TodoItem<br/>真外鍵・cascade")]
    end

    note -.->|"編譯期檢查"| analyzer
    note --> reg
    todo --> reg
    reg -->|"ApplyLabelModel<br/>每型別自動生成連結表"| db
    app -->|"貼標/查詢"| store
    store --> label
    store --> link1
    store --> link2
```

## 為什麼需要它

EF Core 沒有內建多型關聯(polymorphic association)。「標籤 A 貼在實體 B 上」的 B 可能是 `Note`、`TodoItem`、`CalendarEvent`——它們是不同的表,所以每個人都得自己土法煉鋼一次。

**Before**(每加一個模組就要手工開一張 join table + 重寫一次查詢):

```csharp
public class NoteLabel     { public int NoteId; public int LabelId; }
public class TodoItemLabel { public int TodoItemId; public int LabelId; }
// ...第 N 個模組,第 N 張手工表,第 N 份重複的 Attach/Detach/Query 程式碼
```

**After**(一行註冊,表自動長出來,查詢統一走 `ILabelStore`):

```csharp
services.AddLabeling<AppDbContext>(r =>
{
    r.Labelable<Note>(n => n.Title);
    r.Labelable<TodoItem>(t => t.Content);
});
```

## 快速開始

```
dotnet add package Cornhsu.Labeling.EntityFrameworkCore
```

**1. 實體實作 `ILabelable<TKey>`**(不要求繼承任何基底類別;`int`、`Guid` 等主鍵都支援,可混用):

```csharp
public class Note : ILabelable<Guid>
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
}

public class TodoItem : ILabelable<int>     // 既有專案的 int 流水號主鍵直接可用
{
    public int Id { get; set; }
    public string Content { get; set; } = "";
}
```

**2. 註冊**(主鍵型別自動推斷,不用寫第二個型別參數):

```csharp
services.AddDbContext<AppDbContext>(o => o.UseSqlite(cs));
services.AddLabeling<AppDbContext>(r =>
{
    r.Labelable<Note>(n => n.Title);
    r.Labelable<TodoItem>(t => t.Content);
});
```

每個型別的連結表名稱是 `LabelLink_` + 它的型別鍵(type key),而型別鍵預設取類別名——
所以之後把 `Note` 改名,它的表也會跟著改名(下一個 migration 會 drop 掉 `LabelLink_Note`、
以新名稱另建一張空表)。類別名稱可能會改的話,註冊時把鍵釘住:
`r.Labelable<Note>(n => n.Title, typeKey: "Note")`。前綴與 `Label` 表名分別是
`r.LinkTablePrefix` 與 `r.LabelTableName`;請在註冊的 callback 裡設定——它們會進 EF model,
`AddLabeling` 跑完、registry 封存之後就不能再改。

泛型的實體型別一定要釘住型別鍵。預設取的是 CLR 名稱,`Box<int>` 會得到 ``Box`1``:表名帶反引號,
而且所有 `Box<…>` 共用這個鍵,第二個建構型別就註冊不進去。

**3. DbContext 一行掛上:**

```csharp
public class AppDbContext : DbContext
{
    private readonly LabelRegistry _registry;
    public AppDbContext(DbContextOptions<AppDbContext> options, LabelRegistry registry)
        : base(options) => _registry = registry;

    protected override void OnModelCreating(ModelBuilder b) => b.ApplyLabelModel(_registry);
}
```

**4. 用:**

```csharp
await store.AttachAsync(note, "論文", "急件");             // 標籤不存在會自動建立
var all   = await store.FindByLabelAsync("論文");          // 跨型別,IReadOnlyList<LabelHit>
var notes = await store.QueryByLabelAsync<Note>("論文");   // 強型別 IQueryable<Note>

// 多標籤 AND / OR:
var urgent = await store.FindByLabelsAsync(
    new[] { "論文", "急件" }, LabelMatch.All);             // 同時標了論文「和」急件
var either = await store.QueryByLabelsAsync<Note>(
    new[] { "論文", "急件" }, LabelMatch.Any);             // 標了論文「或」急件

// 清單畫面一次讀 50 筆的標籤(一次查詢,不是 50 次):
var labelsByNote = await store.GetLabelsOfManyAsync(visibleNotes);
foreach (var n in visibleNotes)
    Render(n, labelsByNote[n]);                            // 每個實體保證有項目(可能為空清單)

// 批次貼標(多選後「全部加上急件」;冪等;所有連結在一次 SaveChanges 寫入,
// 需要自動建立的標籤則會在那之前逐一存檔):
await store.AttachManyAsync(selectedNotes, new[] { "急件" });

// 「策展式」標籤的 App(標籤帶顏色/圖示、由管理介面精心建立)可停用自動建立:
// r.AutoCreateLabels = false;   ← 註冊時設定
// 之後 AttachAsync 遇到不存在的標籤會拋出清楚的例外,而不是默默建一個裸標籤

// 跨型別命中的主鍵型別可能不同(Note 是 Guid、TodoItem 是 int),
// 所以 LabelHit.EntityId 是 object;需要強型別時:
var todoIds = all
    .Where(h => h.EntityClrType == typeof(TodoItem))
    .Select(h => h.EntityIdAs<int>());
```

完整可執行範例見 [samples/MinimalConsole](samples/MinimalConsole/Program.cs)。

## 管理標籤

標籤也可以事先建立、組成階層,並透過同一個 `ILabelStore` 維護:

```csharp
// 策展式標籤:事先建立,帶顏色、圖示與父標籤
var work   = await store.CreateAsync("工作", color: "#FF5722", icon: "briefcase");
var review = await store.CreateAsync("審稿", parentId: work.Id);    // 「工作」的子標籤
await store.RenameAsync(review.Id, "同儕審稿");             // 連結存的是 Id,不受影響
await store.UpdateAsync(work.Id, l => l.SortOrder = 1);     // Id 以外的欄位都能改;改 ParentId 會檢查循環
var found  = await store.FindAsync("工作");                 // 沒有這個標籤時回傳 null
var labels = await store.GetAllAsync();                     // 依 SortOrder、再依 Name 排序

// 查詢預設含子孫標籤:查「工作」也會找到標了「同儕審稿」的東西
var underWork = await store.FindByLabelAsync("工作");
var onlyWork  = await store.FindByLabelAsync("工作", includeDescendants: false);

await store.DetachAsync(note, "急件");                      // 沒貼著的名稱會被忽略
var noteLabels = await store.GetLabelsOfAsync(note);
await store.ReplaceLabelsAsync(note, new[] { "論文", "同儕審稿" });   // 標籤變成剛好這幾個,一次存檔
var suggestions = await store.SuggestLabelsAsync("論");     // 自動完成:開頭相符的標籤,最多 10 筆
var withoutPaper = await store.QueryWithoutLabelsAsync<Note>(new[] { "論文" });   // 沒貼這些標籤的;可以繼續組合

// 標籤雲:標籤 Id → 跨所有型別的連結數。完全沒被用到的標籤不會出現在字典裡。
var counts = await store.GetUsageCountsAsync();
var uses   = counts.GetValueOrDefault(work.Id);

// 重複的標籤(「同儕審稿」與「審稿中」):把連結全部搬到其中一個,刪掉另一個
var dup = await store.CreateAsync("審稿中");
await store.MergeAsync(sourceId: dup.Id, targetId: review.Id);   // 一次存檔;什麼時候會拋例外見下方

await store.DeleteAsync(review.Id);    // 各型別的連結由 cascade delete 清除;
                                       // 還有子標籤時會拋例外
```

`ReplaceLabelsAsync` 是標籤編輯器「儲存」鈕需要的動作。呼叫之後,實體會剛好貼著你列出的標籤:沒列到的撕掉,
缺的補上,留下來的連結保留原本的 `AttachedAt`。連結的增減在同一次 `SaveChanges` 裡,要嘛全部生效,要嘛全部不生效。
要自動建立的標籤跟 `AttachAsync` 一樣會先存檔,所以連結存檔失敗時它們仍會留著。空清單會撕掉全部,
也因此刻意沒有 `params` 多載:忘了填名稱不該把標籤清光。實體已經剛好貼著這些標籤時,不會存檔。

`SuggestLabelsAsync` 在資料庫比對,所以分不分大小寫看 provider 與 collation。
`QueryWithoutLabelsAsync` 回傳可以繼續組合的 `IQueryable`,完全沒貼標籤的實體也算在內,預設連貼了子孫標籤的也一起排除。

`MergeAsync` 把一個標籤併進另一個,一次 `SaveChanges`:只貼來源的實體改貼目標,保留原本的 `AttachedAt`;
兩個都貼的留目標的連結;來源的子標籤搬到目標底下;最後刪掉來源。連結直接從連結表讀,所以被你的查詢篩選器濾掉的實體
(例如軟刪除的)也會一起搬。目標保留自己的名稱、顏色、圖示與父標籤。兩個參數都是標籤 Id,呼叫時請寫出參數名:
寫反會刪錯標籤。目標是來源的子孫,或你自己的資料表還有外鍵指著來源(例如單選的分類欄位)時,會拋
`InvalidOperationException`,什麼都不動:刪掉來源會依刪除行為把它們設成 null、連資料一起刪掉,或讓存檔失敗,
而套件不知道它們該改指哪裡。先把它們改指目標並存檔,再合併。以 `Label.Id` 為主鍵的 1:1 伴生表(見「擴充 Label」)不算在內,
它跟 `DeleteAsync` 一樣依刪除行為處理。

想讓每個吃名稱的操作在任何資料庫上都走同一套規則,在 `AddLabeling` 裡設定 `NameNormalizer`,例如 `r.NameNormalizer = n => n.ToLowerInvariant();`。
既有的標籤不會被改寫,不符合規則的要先改名。registry 封存後不能再換。

`UpdateAsync` 只改你傳入的那個標籤。lambda 裡可以經 `Parent` 或 `Children` 搬移別的標籤;
改別的標籤的欄位、帶進新標籤、刪掉或移出任何標籤(包括正在更新的這一個)、改別的標籤的追蹤狀態、新增或刪掉連結,
都會拋 `InvalidOperationException`、什麼都不存——請改用 `UpdateAsync`、`RenameAsync`、`CreateAsync`、`DeleteAsync`、
`AttachAsync` 或 `DetachAsync`。lambda 對你自己的實體做的修改會跟著這次更新一起存。更新被拒絕時,store 會撤掉屬性值的修改,
以及經 context 加入、移除、Detach 的實體;但經你自己實體的導覽屬性做的修改(集合加入、多對多、把參考指向新的實體)
不在還原範圍,context 關掉自動偵測變更時 store 也完全不看你的實體。另外幾個邊角:更新等資料庫回應的期間,別的程式碼對追蹤中實體的修改
分不出來,會被當成這次更新的一起撤掉;`CascadeDeleteTiming = Never` 時,lambda 裡刪掉帶有連結的實體會拋例外;
lambda 裡自己呼叫 `SaveChanges`、或自己 Attach 標籤,都不在保證範圍內。

## 不用 DI 容器

把服務當單例持有的桌面 App(WPF、WinForms)或小型主控台工具,可以直接建立 store。
registry 必須是 DbContext 傳給 `ApplyLabelModel` 的同一個實例,而且全 App 只能有一個:

```csharp
var registry = new LabelRegistry();
registry.Labelable<Note>(n => n.Title);
registry.Labelable<TodoItem>(t => t.Content);

using var db = new AppDbContext(options, registry);
var store = LabelStoreFactory.Create(db, registry);   // 第三個參數可選:ILogger<ILabelStore>
```

store 不擁有 DbContext,釋放它仍是你的責任。`Create` 會像 `AddLabeling` 一樣封存 registry,封存後進 EF model 的設定就固定了:
所有型別與 `LabelTableName`、`LinkTablePrefix` 都要在第一次呼叫之前設定完,之後再呼叫 `Labelable` 或改這兩個屬性會拋例外。
`AutoCreateLabels` 隨時都能改。同一個 registry 建立更多 store(例如每個 DbContext 一個)沒有問題。

## 使用 EF Core Migrations

`ApplyLabelModel` 會把 `Label` 與每個型別的 `LabelLink_*` 表加進你的 model,
所以 `dotnet ef migrations add` 會自動產生這些表(含完整外鍵),不需要額外設定。

但有一個必知的細節:DbContext 的建構子需要 `LabelRegistry`,而 `dotnet ef` 只有在你的 App
會建立 host(ASP.NET Core 或 .NET Generic Host)時,才能從 DI 容器取得它;否則你必須提供一個
`IDesignTimeDbContextFactory`——**這對非 ASP.NET 應用(WPF、主控台等)尤其重要**:

```csharp
public class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        // 這裡註冊的型別必須與執行時期(AddLabeling)一致
        var registry = new LabelRegistry();
        registry.Labelable<Note>(n => n.Title);
        registry.Labelable<TodoItem>(t => t.Content);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("DataSource=app.db")
            .Options;
        return new AppDbContext(options, registry);
    }
}
```

## 擴充 Label

`Label` 刻意精簡,只有「視覺識別」層級的欄位:`Name`、`Color`、`Icon`、階層與排序。
這是有意的邊界——**帶業務語意的欄位(標籤型別、模組/租戶隔離、權限…)套件不碰**,
因為它無法理解、也無法替你把關這些概念。

需要 app 專屬欄位時,用一張 **1:1 伴生表**指向 `Label.Id`,把套件的貼標能力與你的業務資料分開:

```csharp
// 你的伴生表:放套件不該懂的欄位
public class LabelMeta
{
    public Guid LabelId { get; set; }          // 1:1 指向 Cornhsu Label
    public Label Label { get; set; } = default!;
    public string LabelType { get; set; } = "標籤";   // 你的業務語意
    public string? AllowedModule { get; set; }
}

// 你自己的 DbContext 設定(與 ApplyLabelModel 並存)
b.Entity<LabelMeta>(e =>
{
    e.HasKey(x => x.LabelId);
    e.HasOne(x => x.Label).WithOne()
     .HasForeignKey<LabelMeta>(x => x.LabelId)
     .OnDelete(DeleteBehavior.Cascade);        // 標籤刪除時,附屬資料一起清掉
});
```

> 為什麼不用「繼承 Label」的方式?因為那會逼整個套件泛型化、也把侵入性帶回來——
> 就跟本套件在 §設計取捨 拒絕「要求實體繼承共同基底」是同一個理由。
> 精簡 + 伴生表,讓不需要擴充的使用者零負擔,需要的人也有乾淨的出路。

## 設計取捨

「標籤 A 貼在實體 B 上」要記在某張表,但 B 是不同的表。三條路:

### 方案 A:一張表通吃(discriminator column)

```
LabelLink(LabelId, EntityType TEXT, EntityId GUID)
```

| | |
|---|---|
| ✅ | 跨型別查詢一次 SQL 搞定 |
| ✅ | 新增模組零成本 |
| ❌ | **`EntityId` 無法建外鍵**——資料庫不知道它指向哪張表 |
| ❌ | 刪掉一則筆記,連結留下來變孤兒,只能靠應用層自己清 |
| ❌ | `EntityType` 存字串,重構改類別名稱就爆炸 |

### 方案 B:每型別一張 join table ← **選這個**

```
LabelLink_Note(LabelId → Label.Id, EntityId → Note.Id)
LabelLink_TodoItem(LabelId → Label.Id, EntityId → TodoItem.Id)
```

| | |
|---|---|
| ✅ | **真外鍵**,資料庫把關,cascade delete 自動清乾淨 |
| ✅ | 型別安全;註冊時釘住型別鍵,重構改類別名也不會壞 |
| ❌ | 跨型別查詢要合併 N 張表 |
| ❌ | 新增模組要新增表 ← **唯一痛點,而消除它就是本套件的價值** |

### 方案 C:所有實體繼承共同基底(TPH)

| | |
|---|---|
| ✅ | 模型最乾淨 |
| ❌ | **侵入性極高**,強迫使用者改既有繼承結構 |
| ❌ | C# 單一繼承——使用者的類別若已有基底類別,直接無解 |

### 決策與理由

**選 B。** 用泛型 `LabelLink<TEntity, TKey>` 讓 EF Core 為每個註冊型別自動產生一張表(EF Core 支援把封閉泛型型別當作獨立實體),把方案 B 唯一的痛點自動化掉。

> **拿到方案 B 的外鍵完整性,但不用付方案 B 的手工成本。**

跨型別查詢的效能代價是真的(N 個型別 = N 次查詢),但它是**可測量、可優化**的;而失去外鍵完整性是**不可逆的架構債**。用效能換正確性,划算。

另一個正規化紅利:標籤名稱只存一份,所有連結都用 `LabelId` 指向它,所以「重新命名標籤」是一次 O(1) 的 UPDATE,不需要任何 cascade。

## 編譯期防呆(Roslyn Analyzer)

套件內建 analyzer,安裝即生效,兩條規則:

| 規則 | 情境 | 為什麼 |
|---|---|---|
| `CHSU001` | 型別實作了 `ILabelable<TKey>`,但編譯單元內沒有 `r.Labelable<T>()` 註冊 | 執行期貼標/查詢會拋「型別未註冊」——把錯誤提前到編譯期 |
| `CHSU002` | 型別只實作了非泛型 `ILabelable`(marker) | 註冊時必因「無法推斷主鍵型別」拋例外 |

完整說明、範例與修法:[docs/analyzer-rules.md](docs/analyzer-rules.md)。

註冊發生在其他組件,或透過泛型 helper 註冊(`r.Labelable<T>()` 的 `T` 是型別參數)時,
`CHSU001` 會誤報,請在該型別周圍用 `#pragma warning disable CHSU001`,
或在 .editorconfig 針對宣告它的檔案靜音(.editorconfig 的嚴重度以檔案為單位,無法指定型別)。

## 效能

樸素實測(SQLite 檔案資料庫、5 個註冊型別 × 10,000 筆實體、約 12 萬筆連結,
中位數,一般桌機;harness 見 [samples/Benchmark](samples/Benchmark/Program.cs)):

| 操作 | 中位數 |
|---|---|
| `FindByLabelAsync`(10% 命中 = 5,000 筆、跨 5 型別) | ~21 ms |
| `FindByLabelAsync`(0.1% 命中 = 50 筆) | ~1 ms |
| `FindByLabelAsync`(含子孫階層、500 筆) | ~3 ms |
| `QueryByLabelAsync<T>` + `CountAsync` | ~1 ms |
| 50 筆逐筆 `GetLabelsOfAsync`(N+1 反模式) | ~5 ms |
| `GetLabelsOfManyAsync`(50 筆一次查詢) | ~1 ms |
| `QueryByLabelsAsync<T>`(All / Any,2 標籤) | ~2 ms |
| `FindByLabelsAsync`(All,2 標籤、跨 5 型別) | ~28 ms |

結論:跨型別查詢的「每型別一次查詢」樸素策略在此規模綽綽有餘,所以不做查詢合併優化。
清單畫面請用 `GetLabelsOfManyAsync`,不要在迴圈裡呼叫 `GetLabelsOfAsync`
(本機 SQLite 差 5 倍;有網路延遲的資料庫差的是 49 次 roundtrip)。

以名稱查詢的 API 把全部名稱放進一條查詢(每個名稱一段 `UNION ALL`,一條最多 100 個名稱),含子孫時再讀一次階層,
比對規則交給資料庫的 collation。1.1.0 是一次撈出全部標籤、在記憶體比對名稱;benchmark 上兩者的差異在量測雜訊之內,
LocalDB 上 50 個、100 個名稱分別約 7 ms、9 ms,與 1.1.0 相當。

`LabelMatch.All` 給超過 8 個名稱時換一種查法:每個名稱一個條件的寫法撐不住(SQL Server 在二十個名稱左右就拋 8623),
所以 store 一次撈出這些標籤的 (實體, 標籤) 配對、在記憶體算出每個名稱都有的實體,`QueryByLabelsAsync` 回傳以那些實體主鍵查詢的查詢。
LocalDB 上 250 個名稱約 35–50 ms、500 個約 60–80 ms。這組實體在呼叫當下就定了(見「限制」)。

`UpdateAsync` 每次呼叫會把 DbContext 追蹤中的所有項目看過兩遍:lambda 執行前一遍(開著自動偵測時先整個偵測一次,
再記下每一項的狀態),更新被擋下或存檔失敗時才還原得回去;lambda 執行後一遍,才分得出 lambda 改了什麼,
經 `Parent` 或 `Children` 導覽屬性換的父標籤也才檢查得到循環。所以成本跟 context 追蹤的實體數成正比:開著自動偵測時,
每次呼叫比單純的 `SaveChanges` 多一次完整的變更偵測(lambda 之前那次),被拒絕時還要走過追蹤器把它們放回去。
追蹤 1,000 個標籤、另加 10,000 個其他實體時(SQLite in-memory、兩台一般桌機),開著自動偵測每次約 5–15 ms、
關掉約 3–6 ms,與同一台機器上的 1.1.0 同一個量級。追蹤的實體不多的 context(例如讀清單時用 `AsNoTracking()`)感覺不到差別。

## 限制

- **實體主鍵支援 `int`/`long`/`Guid`/`string` 等具備相等運算子的型別,可在同一個 App 混用**;但 `Label` 本體的主鍵固定是 `Guid`(它是套件自有的表)。
- **`LabelHit.EntityId` 是 `object`**——跨型別查詢的命中可能來自不同主鍵型別,這是泛型主鍵的必要代價;用 `EntityIdAs<TKey>()` 取回強型別。
- **跨型別查詢是 N 次查詢**(N = 已註冊型別數)。樸素版先行,實測有瓶頸再優化成 `UNION ALL`。
- **`QueryByLabelAsync`/`QueryByLabelsAsync` 回傳的查詢反映的是呼叫當下的標籤連結**:名稱(含子孫)在呼叫時就解析好,
  `LabelMatch.All` 給超過 8 個名稱時連符合的實體也在呼叫時算好,之後貼上或撕掉的連結不會改變這個查詢的結果。
  要最新結果請重新呼叫,不要重複列舉先前拿到的查詢。
- **你的查詢篩選器(例如軟刪除)作用在實體上,不在連結上。** `QueryByLabelAsync`、`QueryByLabelsAsync`、`QueryWithoutLabelsAsync`
  回傳的是你的實體集合上的查詢,篩選器照樣生效;要連被濾掉的一起看,在回傳的查詢上呼叫 `IgnoreQueryFilters()`
  (EF Core 10 可以用 `IgnoreQueryFilters(["SoftDelete"])` 只關那一個具名篩選器)。跨型別的 `FindByLabelAsync`、`FindByLabelsAsync`
  也會套用篩選器,而且關不掉;需要看到被濾掉的實體時,請改用指定型別的查詢。`GetUsageCountsAsync` 直接數連結,
  被濾掉的實體也算在次數裡。`GetLabelsOfAsync`、`GetLabelsOfManyAsync` 讀的是你傳進去的實體,`MergeAsync` 也會搬被濾掉的實體的連結。
- **`LabelRegistry` 必須全 App 單例。** EF Core 的 model cache 以 DbContext 型別為 key;同一個 DbContext 型別拿到不同 registry 會拿到錯的快取 model 且不會報錯。`AddLabeling` 已自動註冊為 Singleton。多租戶各自不同的可標記型別不支援(需自訂 `IModelCacheKeyFactory`)。
- **標籤名稱全域唯一,包含跨階層**——「工作/雜項」和「生活/雜項」不能各有一個叫「雜項」的子標籤。
  這是刻意取捨:整個 API 以名稱定址(`AttachAsync`、`FindByLabelAsync` 都吃名稱字串),
  一旦允許不同父層下同名,所有名稱定址的呼叫都會變成歧義。
  需要這種結構時,請把限定詞放進名稱本身(如「生活·雜項」)。
  未來若支援每父層唯一,勢必伴隨路徑定址(`"生活/雜項"`)的 API 改版,那會是之後某個 major 的破壞性變更。
- **標籤名稱會自動去除前後空白**(所有輸入入口一致);大小寫語意交由資料庫 collation 決定(SQLite 預設區分大小寫、SQL Server 預設不區分),
  每個吃名稱的方法都一樣。collation 管的不只大小寫:SQL Server 的 collation(連區分大小寫的 `_CS_AS` 也是)還把全形與半形、
  `ß` 與 `ss`、連字、平假名與片假名視為相同,並忽略尾端空白。要「完全相同才算」,請在 `ApplyLabelModel` 之後
  用 `b.Entity<Label>().Property(l => l.Name).UseCollation(…)` 給 `Label.Name` 二進位比對的 collation——
  SQL Server 用 `_BIN2`、PostgreSQL 用 `"C"`、SQLite 維持預設的 `BINARY`;改 collation 需要一次 migration。
- **get-or-create 標籤有競態**:兩條路徑同時建同名標籤會撞 unique index,以「重讀驗證後採用既有標籤」處理;若重讀發現不是同名競態,原例外照拋。
- **`MergeAsync` 執行途中貼到來源的連結可能會消失。** 合併先讀來源的連結、再存檔;這兩步之間別人貼到來源的連結,
  會跟著來源被 cascade 刪掉,而且沒有錯誤訊息。請在沒有人正在用那個標籤貼標時合併。
- **並發修改保護**:`Label.ConcurrencyStamp` 是並發戳記(每次透過 store 修改就輪換,不依賴資料庫功能,所有 provider 行為一致)。兩邊同時修改同一個標籤時,後存檔的一方會得到 `DbUpdateConcurrencyException` 而不是默默蓋掉對方——請接住這個例外,重讀後重試或提示使用者。例外拋到你手上之前,store 已經把它正在寫的標籤(更新的那一個,以及 `UpdateAsync` 的 lambda 搬移的標籤)從資料庫重讀,所以透過同一個 store(同一個 context)重讀拿到的就是資料庫的值,重試也才可能成功。這次重讀也會丟掉你自己對那些標籤做、還沒存的修改;衝突若出在你自己改過的別的東西上,store 不會動它。
- **測試涵蓋 SQLite、SQL Server、PostgreSQL** 三個 provider(同一套測試,CI 每次都跑,EF Core 8;EF Core 9 / 10 那兩條只跑 SQLite)。注意名稱大小寫語意隨 collation 而異:SQLite 預設區分大小寫、SQL Server 預設不區分。
- **`ILabelStore` 的寫入方法會呼叫你的 DbContext 的 `SaveChangesAsync`**——如果同一個 context 裡有其他未存檔的變更,會被一起送出。這是「與應用共用 DbContext」模式的固有取捨;若要隔離,請用獨立的 DbContext scope 呼叫 store。寫入方法拋出例外時(更新被擋下或存檔失敗),會先把自己對 context 做的修改撤掉,它們不會在之後被誤存,context 也還能繼續用。你自己未存的變更原樣保留,只有一個例外:並發衝突之後,正在寫的那個標籤會被重讀(見上面的「並發修改保護」)。在你自己開的交易裡(`BeginTransaction` 或 `TransactionScope`),寫入失敗時就算 EF 已經接受了也會撤回,因為你可能接著 rollback:這次動到的標籤與連結會回到呼叫前的樣子,連原值與並發戳記一起,所以 rollback 之後透過同一個 store 重試就能成功。同一次存檔裡被 EF 接受的、你自己的修改不在撤回之列;context 裡帶著這種修改的話,rollback 之後請照 EF Core 的建議丟掉它。
- **只支援 EF Core 8+**。相依樓地板是 8.0.11(8.0 系列中已修補已知弱點通報的版本),消費端用 EF Core 9/10 會自動 unify。
- 測試請用 **SQLite in-memory,不要用 EF InMemory Provider**——後者不執行外鍵約束,測不到本套件的核心保證。

## 另見

[**EF Core 的多型標籤要怎麼做**](https://cornhsu.com/articles/ef-core-polymorphic-tagging)
—— 講的是整個品類而不是這個套件:為什麼關聯式資料庫本來就無法對泛型外鍵做約束、
四種可行架構各自的代價、怎麼選,以及四個會後悔的坑。文章推薦的正是本套件採用的架構,
但寫給「永遠不會安裝它的人」也讀得下去 —— 自己手寫大約是一百行的事。

## 授權

MIT
