using System.IO;
using materials.Models;
using materials.Services;

namespace materials.Tests
{
    /// <summary>出入庫：入庫、出料（多項、出貨單號）、借出（預計歸還）、歸還（可分次），以及存檔相容性。</summary>
    public class StockServiceTests
    {
        private static readonly DateTime Now = new(2026, 10, 8, 9, 30, 0);

        private static MaterialItem Item(decimal qty = 10) => new() { Name = "A4 紙", Spec = "80g", Unit = "包", Quantity = qty };

        [Theory]
        [InlineData(RecordKind.In, 0, "", "", StockError.QuantityNotPositive)]
        [InlineData(RecordKind.In, 5, "", "", StockError.None)]
        [InlineData(RecordKind.Out, 5, "", "", StockError.PurposeRequired)]
        [InlineData(RecordKind.Out, 5, "  ", "", StockError.PurposeRequired)]
        [InlineData(RecordKind.Out, 11, "印表機", "", StockError.NotEnoughStock)]
        [InlineData(RecordKind.Out, 10, "印表機", "", StockError.None)]
        [InlineData(RecordKind.Lend, 3, "會議", "", StockError.BorrowerRequired)]
        [InlineData(RecordKind.Lend, 3, "", "小王", StockError.None)]
        [InlineData(RecordKind.Lend, 11, "", "小王", StockError.NotEnoughStock)]
        public void Check_ValidatesQuantityPurposeAndBorrower(RecordKind kind, int qty, string purpose, string borrower, StockError expected) =>
            Assert.Equal(expected, StockService.Check(kind, 10, qty, purpose, borrower));

        [Fact]
        public void Check_RejectsTooLongText() =>
            Assert.Equal(StockError.TextTooLong, StockService.Check(RecordKind.Out, 10, 1, new string('字', StockService.MaxTextLength + 1)));

        [Fact]
        public void Check_ReturnCannotExceedOutstanding()
        {
            Assert.Equal(StockError.MoreThanOutstanding, StockService.Check(RecordKind.Return, 0, 3, outstanding: 2));
            Assert.Equal(StockError.None, StockService.Check(RecordKind.Return, 0, 2, outstanding: 2));
        }

        [Fact]
        public void StockIn_AddsQuantityAndRecords()
        {
            var item = Item();
            var r = StockService.StockIn(item, 5, " 採購 ", Now);

            Assert.Equal(15, item.Quantity);
            Assert.Equal(Now, item.UpdatedAt);
            Assert.Equal((RecordKind.In, 5m, "採購", 15m), (r.Kind, r.Quantity, r.Purpose, r.Balance));
            Assert.Equal((item.Id, "A4 紙", "80g", "包"), (r.ItemId, r.ItemName, r.ItemSpec, r.Unit));
            Assert.Equal("+5 包", r.QuantityDisplay);
        }

        /// <summary>出一項（測試用的簡寫）。</summary>
        private static StockRecord Out(MaterialItem item, decimal qty, string purpose, DateTime time, string taker = "小王") =>
            StockService.Issue([new IssueLine(item, qty)], taker, purpose, time, time, "20261008-001")[0];

        [Fact]
        public void StockIn_UsesChosenDate()
        {
            var item = Item();
            var r = StockService.StockIn(item, 1, "", Now, date: new DateTime(2026, 10, 1));
            Assert.Equal(new DateTime(2026, 10, 1, 9, 30, 0), r.Time); // 選的日期 + 現在的時刻
            Assert.Equal(Now, item.UpdatedAt);
        }

        [Fact]
        public void Issue_SeveralItemsShareSlipNo()
        {
            var paper = Item();
            var pen = new MaterialItem { Name = "原子筆", Unit = "支", Quantity = 20 };
            var date = new DateTime(2026, 10, 5);

            var records = StockService.Issue([new(paper, 2.5m), new(pen, 3)], " 小王 ", "3F 印表機", date, Now, "20261005-001");

            Assert.Equal((7.5m, 17m), (paper.Quantity, pen.Quantity));
            Assert.Equal(2, records.Count);
            Assert.All(records, r =>
            {
                Assert.Equal((RecordKind.Out, "小王", "3F 印表機", "20261005-001"), (r.Kind, r.Borrower, r.Purpose, r.SlipNo));
                Assert.Equal(new DateTime(2026, 10, 5, 9, 30, 0), r.Time);
            });
            Assert.Equal("−2.5 包", records[0].QuantityDisplay);
            Assert.Equal("領料人 小王 · 用在：3F 印表機 · 單號 20261005-001", records[0].Detail);
            Assert.Equal(Now, paper.UpdatedAt); // 最後修改是實際操作的時間，不是補登的日期
        }

        [Theory]
        [InlineData("", "印表機", StockError.TakerRequired)]
        [InlineData("小王", " ", StockError.PurposeRequired)]
        public void CheckIssue_RequiresTakerAndPurpose(string taker, string purpose, StockError expected) =>
            Assert.Equal((expected, -1), StockService.CheckIssue([new(Item(), 1)], taker, purpose));

        [Fact]
        public void CheckIssue_ChecksEachLineAndSameItemTotal()
        {
            var item = Item(10);
            var other = Item(1);
            Assert.Equal((StockError.NoLines, -1), StockService.CheckIssue([], "小王", "用途"));
            Assert.Equal((StockError.QuantityNotPositive, 1), StockService.CheckIssue([new(item, 1), new(other, 0)], "小王", "用途"));
            Assert.Equal((StockError.NotEnoughStock, 1), StockService.CheckIssue([new(item, 6), new(item, 5)], "小王", "用途"));
            Assert.Equal((StockError.None, -1), StockService.CheckIssue([new(item, 6), new(item, 4)], "小王", "用途"));
        }

        [Fact]
        public void Issue_Invalid_ThrowsWithoutChangingStock()
        {
            var item = Item();
            var other = Item(1);
            Assert.Throws<InvalidOperationException>(() =>
                StockService.Issue([new(item, 2), new(other, 5)], "小王", "用途", Now, Now, "x"));
            Assert.Equal((10m, 1m), (item.Quantity, other.Quantity)); // 檢查在前，失敗時一項都不會扣
        }

        /// <summary>紙 10 → 出料 4 → 入庫 5 → 剩 11；筆 20 → 出料 3 → 剩 17。</summary>
        private static (List<StockRecord> Records, List<MaterialItem> Items, MaterialItem Paper, MaterialItem Pen) IssuedSlip()
        {
            var paper = Item();
            var pen = new MaterialItem { Name = "原子筆", Unit = "支", Quantity = 20 };
            var records = StockService.Issue([new(paper, 4), new(pen, 3)], "小王", "3F", Now, Now, "S1");
            records.Add(StockService.StockIn(paper, 5, "", Now));
            return (records, [paper, pen], paper, pen);
        }

        [Fact]
        public void DeleteSlip_ReturnsStockAndFixesLaterBalances()
        {
            var (records, items, paper, pen) = IssuedSlip();
            StockService.DeleteSlip(records, items, "S1", Now);
            Assert.Equal((15m, 20m), (paper.Quantity, pen.Quantity));
            Assert.Equal((RecordKind.In, 15m), (Assert.Single(records).Kind, records[0].Balance));
            Assert.Throws<InvalidOperationException>(() => StockService.DeleteSlip(records, items, "S1", Now)); // 不會加回兩次
            Assert.Throws<InvalidOperationException>(() => StockService.DeleteSlip(records, items, "", Now));
        }

        [Fact]
        public void DeleteSlip_DeletedMaterialOnlyLosesRecord_AndTooMuchStockIsRefused()
        {
            var (records, items, paper, pen) = IssuedSlip();
            items.Remove(pen);
            paper.Quantity = QuantityText.Max;
            Assert.Equal(StockError.TooMuchStock, StockService.CheckDeleteSlip(records, items, "S1"));
            Assert.Throws<InvalidOperationException>(() => StockService.DeleteSlip(records, items, "S1", Now));
            Assert.Equal(3, records.Count);
            paper.Quantity = 1;
            StockService.DeleteSlip(records, items, "S1", Now);
            Assert.Equal((5m, 17m, 1), (paper.Quantity, pen.Quantity, records.Count));
        }

        [Fact]
        public void EditSlip_AdjustsStockByDifference()
        {
            var (records, items, paper, pen) = IssuedSlip();
            var tape = new MaterialItem { Name = "膠帶", Unit = "捲", Quantity = 6 };
            items.Add(tape);
            var later = Now.AddDays(2);
            // 紙 4 → 6、移除筆、加膠帶 2
            StockService.EditSlip(records, items, "S1", [new(paper, 6), new(tape, 2)], " 小李 ", "4F", Now, later);

            Assert.Equal((9m, 20m, 4m), (paper.Quantity, pen.Quantity, tape.Quantity));
            Assert.Equal(["A4 紙", "膠帶", "A4 紙"], records.Select(r => r.ItemName));
            Assert.Equal([4m, 4m, 9m], records.Select(r => r.Balance)); // 紙 10-6、膠帶 6-2、入庫後 4+5
            Assert.All(records.Take(2), r => Assert.Equal(("小李", "4F", "S1", Now), (r.Borrower, r.Purpose, r.SlipNo, r.Time)));
            Assert.Equal(2, StockService.Slip(records, "S1")!.Lines.Count);

            // 改回來，庫存也完全回到原本
            StockService.EditSlip(records, items, "S1", [new(paper, 4), new(pen, 3)], "小王", "3F", Now.AddDays(-1), later);
            Assert.Equal((11m, 17m, 6m), (paper.Quantity, pen.Quantity, tape.Quantity));
            Assert.Equal(DateText.AtNow(Now.AddDays(-1), later), records[0].Time);
        }

        [Fact]
        public void EditSlip_NoChangeLeavesStockAlone()
        {
            var (records, items, paper, pen) = IssuedSlip();
            var lines = StockService.SlipLines(records, items, "S1");
            StockService.EditSlip(records, items, "S1", lines, "小王", "3F", Now, Now.AddHours(1));
            Assert.Equal((11m, 17m, 3), (paper.Quantity, pen.Quantity, records.Count));
            Assert.Equal(Now, paper.UpdatedAt);
        }

        [Fact]
        public void EditSlip_LimitIsStockPlusOriginal()
        {
            var (records, items, paper, _) = IssuedSlip(); // 紙：庫存 11 + 這張單 4
            Assert.Equal(StockError.None, StockService.CheckEditSlip(records, items, "S1", [new(paper, 15)], "小王", "3F").Error);
            Assert.Equal((StockError.NotEnoughStock, 0), StockService.CheckEditSlip(records, items, "S1", [new(paper, 16)], "小王", "3F"));
            Assert.Throws<InvalidOperationException>(() => StockService.EditSlip(records, items, "S1", [new(paper, 16)], "小王", "3F", Now, Now));
            Assert.Throws<InvalidOperationException>(() => StockService.EditSlip(records, items, "S1", [], "小王", "3F", Now, Now));
            Assert.Equal((11m, 3), (paper.Quantity, records.Count));
            StockService.EditSlip(records, items, "S1", [new(paper, 15)], "小王", "3F", Now, Now);
            Assert.Equal(0, paper.Quantity);
        }

        [Fact]
        public void EditSlip_DeletedMaterialKeepsLineWithoutTouchingStock()
        {
            var (records, items, paper, pen) = IssuedSlip();
            items.Remove(pen);
            var lines = StockService.SlipLines(records, items, "S1");
            Assert.Equal(("原子筆", 0m, 3m), (lines[1].Item.Name, lines[1].Item.Quantity, lines[1].Quantity));
            Assert.Equal((StockError.NotEnoughStock, 1), StockService.CheckEditSlip(records, items, "S1", [lines[0], lines[1] with { Quantity = 4 }], "小王", "3F"));
            StockService.EditSlip(records, items, "S1", [lines[0], lines[1] with { Quantity = 1 }], "小王", "3F", Now, Now);
            Assert.Equal((11m, 17m, 1m), (paper.Quantity, pen.Quantity, records[1].Quantity));
        }

        [Fact]
        public void EditSlip_MergesDuplicateLinesOfSameMaterial()
        {
            var item = Item(10);
            var records = StockService.Issue([new(item, 6), new(item, 4)], "小王", "3F", Now, Now, "S1");
            var line = Assert.Single(StockService.SlipLines(records, [item], "S1"));
            Assert.Equal(10, line.Quantity);
            StockService.EditSlip(records, [item], "S1", [line with { Quantity = 9 }], "小王", "3F", Now, Now);
            Assert.Equal((1m, 9m, 1m), (item.Quantity, Assert.Single(records).Quantity, records[0].Balance));
        }

        [Fact]
        public void Pickable_FiltersByStockCategoryAndKeyword()
        {
            var items = new List<MaterialItem>
            {
                new() { Name = "原子筆", Category = "文具", Spec = "藍", Quantity = 5 },
                new() { Name = "A4 紙", Category = "文具", Quantity = 0 },          // 沒庫存，不列
                new() { Name = "束帶", Category = "五金", Note = "機台配線", Quantity = 100 },
                new() { Name = "抹布", Category = "", Unit = "條", Quantity = 3 },
            };
            string Names(CategoryFilter f, string k) => string.Join(",", StockService.Pickable(items, f, k).Select(i => i.Name));

            Assert.Equal(3, StockService.Pickable(items, CategoryFilter.All, "").Count);
            Assert.Equal("原子筆", Names(CategoryFilter.Of("文具"), ""));
            Assert.Equal("抹布", Names(CategoryFilter.Uncategorized, null!));
            Assert.Equal("束帶", Names(CategoryFilter.All, "配線"));   // 備註
            Assert.Equal("原子筆", Names(CategoryFilter.All, " 藍 "));  // 規格
            Assert.Equal("束帶", Names(CategoryFilter.All, "五金"));   // 分類名稱
            Assert.Equal("", Names(CategoryFilter.Of("五金"), "原子"));
        }

        [Fact]
        public void NextSlipNo_CountsPerDay()
        {
            var day = new DateTime(2026, 12, 10);
            Assert.Equal("20261210-001", StockService.NextSlipNo([], day));
            var records = new List<StockRecord>
            {
                new() { SlipNo = "20261210-001" }, new() { SlipNo = "20261210-002" }, new() { SlipNo = "20261209-007" }, new(),
            };
            Assert.Equal("20261210-003", StockService.NextSlipNo(records, day));
            Assert.Equal("20261209-008", StockService.NextSlipNo(records, day.AddDays(-1)));
        }

        [Fact]
        public void Slip_RebuildsFromRecords()
        {
            var paper = Item();
            var pen = new MaterialItem { Name = "原子筆", Unit = "支", Quantity = 20 };
            var records = StockService.Issue([new(paper, 2), new(pen, 3)], "小王", "週會", Now, Now, "20261008-001");
            records.Add(StockService.StockIn(paper, 1, "", Now));

            var slip = StockService.Slip(records, "20261008-001")!;

            Assert.Equal(("20261008-001", "小王", "週會", Now), (slip.SlipNo, slip.Taker, slip.Purpose, slip.Date));
            Assert.Equal([new SlipLine("A4 紙", "80g", 2, "包"), new SlipLine("原子筆", "", 3, "支")], slip.Lines);
            Assert.Null(StockService.Slip(records, "沒有這張"));
        }

        [Fact]
        public void Documents_GroupsIssuesBySlipNo()
        {
            var paper = Item();
            var pen = new MaterialItem { Name = "原子筆", Unit = "支", Quantity = 20 };
            var records = new List<StockRecord> { StockService.StockIn(paper, 1, "補貨", Now) };
            records.AddRange(StockService.Issue([new(paper, 2), new(pen, 3)], "小王", "週會", Now.AddMinutes(1), Now.AddMinutes(1), "20261008-001"));
            records.Add(new StockRecord { Kind = RecordKind.Out, ItemName = "舊版拿出", Quantity = 1, Time = Now.AddMinutes(2) });
            records.AddRange(StockService.Issue([new(pen, 1)], "小李", "簽到", Now.AddMinutes(3), Now.AddMinutes(3), "20261008-002"));

            var docs = StockService.Documents(records);

            Assert.Equal(["出貨單 20261008-002", "舊版拿出", "出貨單 20261008-001", "A4 紙（80g）"], docs.Select(d => d.Title));
            var slip = docs[2];
            Assert.Equal(2, slip.Lines.Count);
            Assert.Equal("共 2 項", slip.QuantityDisplay);
            Assert.Equal("A4 紙 2 包、原子筆 3 支", slip.ItemsSummary);
            Assert.Equal("領料人 小王 · 用在：週會", slip.Detail);
            Assert.False(docs[1].HasSlip);
            Assert.Equal("", docs[3].ItemsSummary);
        }

        [Theory]
        [InlineData(0, "0+0")]
        [InlineData(5, "0+5")]
        [InlineData(19, "0+19")]
        [InlineData(26, "0+26")]
        [InlineData(27, "0+26 26+1")]
        [InlineData(43, "0+26 26+17")]
        [InlineData(52, "0+26 26+26")]
        [InlineData(60, "0+26 26+26 52+8")]
        public void SlipPages_FillsEachPageBeforeBreaking(int lines, string expected)
        {
            var pages = StockService.SlipPages(lines, 26);
            Assert.Equal(expected, string.Join(" ", pages.Select(p => $"{p.Start}+{p.Count}")));
        }

        [Fact]
        public void LendThenReturnInParts_ClosesLoan()
        {
            var item = Item();
            var (loan, lend) = StockService.Lend(item, 3, "小王", "會議", Now);

            Assert.Equal(7, item.Quantity);
            Assert.Equal((3m, 0m, true), (loan.Quantity, loan.Returned, loan.IsOpen));
            Assert.Equal(loan.Id, lend.LoanId);
            Assert.Equal(3m, StockService.Outstanding([loan])[item.Id]);

            var first = StockService.Return(loan, item, 1, "", Now.AddDays(1));
            Assert.Equal(8, item.Quantity);
            Assert.Equal(2, loan.Outstanding);
            Assert.True(loan.IsOpen);
            Assert.Null(loan.ReturnedAt);
            Assert.Equal((RecordKind.Return, "小王", loan.Id), (first.Kind, first.Borrower, first.LoanId));

            StockService.Return(loan, item, 2, "完好", Now.AddDays(2));
            Assert.Equal(10, item.Quantity);
            Assert.False(loan.IsOpen);
            Assert.Equal(Now.AddDays(2), loan.ReturnedAt);
            Assert.Empty(StockService.Outstanding([loan]));
        }

        [Fact]
        public void Return_MoreThanOutstanding_Throws()
        {
            var item = Item();
            var (loan, _) = StockService.Lend(item, 2, "小王", "", Now);
            Assert.Throws<InvalidOperationException>(() => StockService.Return(loan, item, 3, "", Now));
            Assert.Equal(8, item.Quantity);
        }

        [Fact]
        public void Return_ItemDeleted_ClosesLoanWithoutStock()
        {
            var item = Item();
            var (loan, _) = StockService.Lend(item, 2, "小王", "", Now);

            var r = StockService.Return(loan, null, 2, "", Now);

            Assert.False(loan.IsOpen);
            Assert.Equal("A4 紙", r.ItemName);
            Assert.Equal(0, r.Balance);
        }

        [Fact]
        public void Relink_FindsItemByNameAndSpec_AndUpdatesOpenLoans()
        {
            var old = Item();
            var (open, lendRecord) = StockService.Lend(old, 1, "小王", "", Now);
            var (closed, _) = StockService.Lend(old, 1, "小李", "", Now);
            StockService.Return(closed, old, 1, "", Now);

            // 「清空後匯入」：同名同規格、但是新的物料（Id 不同），單位也改了
            var fresh = new MaterialItem { Name = "a4 紙", Spec = "80G", Unit = "令" };
            StockService.Relink([fresh], [open, closed, lendRecord]);

            Assert.Equal(fresh.Id, open.ItemId);
            Assert.Equal(fresh.Id, closed.ItemId);
            Assert.Equal(fresh.Id, lendRecord.ItemId);
            Assert.Equal(("a4 紙", "令"), (open.ItemName, open.Unit)); // 還沒還清的借出單跟著物料更新
            Assert.Equal(("A4 紙", "包"), (closed.ItemName, closed.Unit)); // 已還清的保留當時的寫法
        }

        [Fact]
        public void Relink_UnknownItem_KeepsReference()
        {
            var (loan, _) = StockService.Lend(Item(), 1, "小王", "", Now);
            var id = loan.ItemId;
            StockService.Relink([new MaterialItem { Name = "別的東西" }], [loan]);
            Assert.Equal(id, loan.ItemId);
        }

        [Fact]
        public void Recent_ReturnsDistinctNewestFirst()
        {
            var item = Item(100);
            var records = new List<StockRecord>
            {
                Out(item, 1, "印表機", Now),
                Out(item, 1, "會議室", Now.AddMinutes(1)),
                Out(item, 1, "印表機", Now.AddMinutes(2)),
                StockService.StockIn(item, 1, "採購", Now.AddMinutes(3)),
            };

            Assert.Equal(["印表機", "會議室"], StockService.Recent(records, r => r.Kind == RecordKind.Out, r => r.Purpose));
        }

        [Fact]
        public void Loan_DisplaysPartialReturn()
        {
            var item = Item();
            var (loan, _) = StockService.Lend(item, 3, "小王", "", Now);
            Assert.Equal("借 3 包", loan.QuantityDisplay);
            StockService.Return(loan, item, 1, "", Now);
            Assert.Equal("未還 2 / 借 3 包", loan.QuantityDisplay);
        }

        [Theory]
        [InlineData(0, "今天")]
        [InlineData(1, "昨天")]
        [InlineData(5, "5 天前")]
        public void DaysAgo_IsFriendly(int days, string expected) =>
            Assert.Equal(expected, StockService.DaysAgo(Now.AddDays(-days), Now));

        [Fact]
        public void DataStore_RoundTripsRecordsAndLoans_AndOldFilesGetItemIds()
        {
            var dir = Path.Combine(Path.GetTempPath(), "MaterialsKeeper-Tests-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(dir, DataStore.FileName);
            try
            {
                var item = Item();
                var (loan, record) = StockService.Lend(item, 2, "小王", "會議", Now);
                DataStore.Save(path, new MaterialData { Items = [item], Records = [record], Loans = [loan] });

                var json = File.ReadAllText(path);
                Assert.Contains("\"Lend\"", json); // 動作存成文字，用記事本打開也看得懂
                Assert.DoesNotContain(nameof(MaterialItem.LentDisplay), json);

                var data = DataStore.Load(path);
                Assert.Equal(item.Id, data.Items[0].Id);
                Assert.Equal((RecordKind.Lend, "小王", 2m), (data.Records[0].Kind, data.Records[0].Borrower, data.Records[0].Quantity));
                Assert.Equal((loan.Id, 2m, true), (data.Loans[0].Id, data.Loans[0].Outstanding, data.Loans[0].IsOpen));

                // 舊版存檔：物料沒有 Id、也沒有紀錄
                File.WriteAllText(path, """{ "Items": [ { "Name": "膠帶" }, { "Name": "剪刀" } ] }""");
                var old = DataStore.Load(path);
                Assert.All(old.Items, i => Assert.Equal(32, i.Id.Length));
                Assert.NotEqual(old.Items[0].Id, old.Items[1].Id);
                Assert.Empty(old.Records);
                Assert.Empty(old.Loans);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        }
    }
}
