using System.IO;
using materials.Models;
using materials.Services;

namespace materials.Tests
{
    /// <summary>另外開的出貨單：編號、檢查、搜尋、複製與存檔（存檔在暫存資料夾進行）。</summary>
    public sealed class ManualSlipServiceTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "MaterialsKeeper-Slips-" + Guid.NewGuid().ToString("N"));

        public ManualSlipServiceTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }

        private static ManualSlip Slip(string no, DateTime date, params (string Name, decimal Qty)[] lines) => new()
        {
            SlipNo = no, Date = date, Taker = "王小明", Purpose = "倉庫整理",
            Lines = lines.Select(l => new ManualSlipLine { Name = l.Name, Quantity = l.Qty, Unit = "個" }).ToList(),
        };

        [Fact]
        public void NextSlipNo_UsesOwnPrefixAndCountsPerDay()
        {
            var day = new DateTime(2026, 12, 18);
            Assert.Equal("M20261218-001", ManualSlipService.NextSlipNo([], day));
            var slips = new[]
            {
                Slip("M20261218-001", day), Slip("M20261218-004", day), Slip("M20261217-009", day.AddDays(-1)),
                Slip("20261218-007", day), // 出料的單號格式不算
            };
            Assert.Equal("M20261218-005", ManualSlipService.NextSlipNo(slips, day));
            Assert.Equal("M20261219-001", ManualSlipService.NextSlipNo(slips, day.AddDays(1)));
        }

        [Fact]
        public void ParseLines_SkipsBlankRowsAndValidates()
        {
            var (lines, error, _) = ManualSlipService.ParseLines(
            [
                new("  延長線 ", "3 孔", "2", "條", "給會議室"),
                new("", "", "", "", ""),
                new("束帶", "", "0.5", "包", ""),
            ]);
            Assert.Null(error);
            Assert.Equal(2, lines.Count);
            Assert.Equal("延長線", lines[0].Name);
            Assert.Equal("給會議室", lines[0].Note);
            Assert.Equal(0.5m, lines[1].Quantity);

            Assert.Equal(-1, ManualSlipService.ParseLines([new("", "", "", "", "")]).Row);
            Assert.NotNull(ManualSlipService.ParseLines([new("", "", "", "", "")]).Error);

            var noName = ManualSlipService.ParseLines([new("A", "", "1", "", ""), new("", "規格", "1", "", "")]);
            Assert.Equal(1, noName.Row);
            Assert.Contains("品名", noName.Error);

            var zero = ManualSlipService.ParseLines([new("A", "", "", "", "")]);
            Assert.Equal(0, zero.Row);
            Assert.Contains("大於 0", zero.Error);

            var bad = ManualSlipService.ParseLines([new("A", "", "兩個", "", "")]);
            Assert.Contains("看不懂", bad.Error);
        }

        [Fact]
        public void CheckSlipNo_RejectsEmptyAndDuplicates()
        {
            var a = Slip("M20261218-001", DateTime.Today);
            Assert.NotNull(ManualSlipService.CheckSlipNo(" ", [a], null));
            Assert.NotNull(ManualSlipService.CheckSlipNo("m20261218-001", [a], null));
            Assert.Null(ManualSlipService.CheckSlipNo("M20261218-001", [a], a.Id)); // 改自己那張不算重複
            Assert.Null(ManualSlipService.CheckSlipNo("自訂-01", [a], null));
            Assert.NotNull(ManualSlipService.CheckSlipNo(new string('1', 31), [a], null));
        }

        [Fact]
        public void Search_MatchesFieldsAndSortsNewestFirst()
        {
            var old = Slip("M20261201-001", new DateTime(2026, 12, 1), ("延長線", 1));
            var mid = Slip("M20261210-001", new DateTime(2026, 12, 10), ("束帶", 2));
            mid.Purpose = "展場佈置";
            var recent = Slip("M20261215-001", new DateTime(2026, 12, 15), ("膠帶", 3));
            var all = new[] { old, mid, recent };

            Assert.Equal([recent, mid, old], ManualSlipService.Search(all, ""));
            Assert.Equal([mid], ManualSlipService.Search(all, "展場"));
            Assert.Equal([old], ManualSlipService.Search(all, "延長"));
            Assert.Equal([recent], ManualSlipService.Search(all, "1215"));
        }

        [Fact]
        public void CopyOf_KeepsContentWithNewIdNumberAndDate()
        {
            var day = new DateTime(2026, 12, 18);
            var src = Slip("M20261201-001", new DateTime(2026, 12, 1), ("延長線", 2));
            src.Note = "急件";
            var copy = ManualSlipService.CopyOf(src, [src], day);
            Assert.NotEqual(src.Id, copy.Id);
            Assert.Equal("M20261218-001", copy.SlipNo);
            Assert.Equal(day, copy.Date);
            Assert.Equal("急件", copy.Note);
            Assert.Equal("延長線", copy.Lines[0].Name);
            copy.Lines[0].Name = "改過";
            Assert.Equal("延長線", src.Lines[0].Name); // 品項是複製的，不會互相影響
        }

        [Fact]
        public void ToSlip_CarriesLineAndSlipNotes()
        {
            var s = Slip("M1", new DateTime(2026, 12, 18), ("延長線", 2));
            s.Lines[0].Spec = "3 孔";
            s.Lines[0].Note = "會議室";
            s.Note = "急件";
            var slip = s.ToSlip();
            Assert.Equal("M1", slip.SlipNo);
            Assert.Equal("王小明", slip.Taker);
            Assert.Equal("急件", slip.Note);
            Assert.Equal(new SlipLine("延長線", "3 孔", 2, "個", "會議室"), slip.Lines[0]);
            Assert.Equal("延長線 2 個", s.ItemsSummary);
        }

        [Fact]
        public void SaveAndLoad_RoundTripsInItsOwnFile()
        {
            var path = Path.Combine(_root, ManualSlipService.FileName);
            Assert.Empty(ManualSlipService.Load(path));

            var s = Slip("M20261218-001", new DateTime(2026, 12, 18), ("延長線", 2), ("束帶", 0.5m));
            s.Note = "急件";
            ManualSlipService.Save(path, [s]);
            Assert.Contains("延長線", File.ReadAllText(path)); // 中文直接存，記事本也看得懂
            Assert.DoesNotContain("ItemsSummary", File.ReadAllText(path)); // 顯示用的欄位不存

            var loaded = Assert.Single(ManualSlipService.Load(path));
            Assert.Equal(s.Id, loaded.Id);
            Assert.Equal(s.SlipNo, loaded.SlipNo);
            Assert.Equal("急件", loaded.Note);
            Assert.Equal(2, loaded.Lines.Count);
            Assert.Equal(0.5m, loaded.Lines[1].Quantity);
        }

        [Fact]
        public void Load_CorruptFileIsBackedUp()
        {
            var path = Path.Combine(_root, ManualSlipService.FileName);
            File.WriteAllText(path, "{ 壞掉的");
            Assert.Empty(ManualSlipService.Load(path));
            Assert.False(File.Exists(path));
            Assert.Single(Directory.GetFiles(_root, ManualSlipService.FileName + ".corrupt-*"));
        }
    }
}
