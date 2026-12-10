using materials.Models;
using materials.Services;

namespace materials.Tests
{
    /// <summary>日期欄的輸入方式、借出的預計歸還日期與逾期顯示、補登日期。</summary>
    public class DateAndDueTests
    {
        private static readonly DateTime Today = new(2026, 12, 10);
        private static readonly DateTime Now = new(2026, 12, 10, 14, 5, 0);

        [Theory]
        [InlineData("2026/12/10", 2026, 12, 10)]
        [InlineData("2026-1-5", 2026, 1, 5)]
        [InlineData(" 2026.03.07 ", 2026, 3, 7)]
        [InlineData("12/1", 2026, 12, 1)]   // 只打月日 → 今年
        [InlineData("20251231", 2025, 12, 31)]
        [InlineData("1205", 2026, 12, 5)]
        [InlineData("２０２６／１２／９", 2026, 12, 9)] // 全形
        [InlineData("26/2/28", 2026, 2, 28)]
        [InlineData("今天", 2026, 12, 10)]
        [InlineData("昨天", 2026, 12, 9)]
        public void TryParse_AcceptsCommonFormats(string text, int y, int m, int d)
        {
            Assert.True(DateText.TryParse(text, Today, out var date));
            Assert.Equal(new DateTime(y, m, d), date);
        }

        [Theory]
        [InlineData("")]
        [InlineData("明年")]
        [InlineData("2026/13/1")]
        [InlineData("2026/2/30")]
        [InlineData("2026//1")]
        [InlineData("123")]
        public void TryParse_RejectsInvalid(string text) => Assert.False(DateText.TryParse(text, Today, out _));

        [Fact]
        public void Format_IsSlashDate() => Assert.Equal("2026/01/05", DateText.Format(new DateTime(2026, 1, 5)));

        [Theory]
        [InlineData(null, "")]
        [InlineData(-3, "已逾期 3 天（預計 2026/12/07 歸還）")]
        [InlineData(0, "今天要還")]
        [InlineData(1, "明天要還")]
        [InlineData(7, "預計 2026/12/17 歸還（還有 7 天）")]
        public void DueText_DescribesDueDate(int? days, string expected) =>
            Assert.Equal(expected, StockService.DueText(days is { } d ? Today.AddDays(d) : null, Today));

        [Fact]
        public void Lend_KeepsDateAndDueDate()
        {
            var item = new MaterialItem { Name = "延長線", Unit = "條", Quantity = 3 };
            var (loan, record) = StockService.Lend(item, 1, "小王", "會議", Now,
                date: new DateTime(2026, 12, 8), due: new DateTime(2026, 12, 20, 17, 0, 0));

            Assert.Equal(new DateTime(2026, 12, 8, 14, 5, 0), loan.LentAt);
            Assert.Equal(loan.LentAt, record.Time);
            Assert.Equal(new DateTime(2026, 12, 20), loan.DueDate); // 只留日期
        }

        [Fact]
        public void Lend_DueBeforeLendDate_Throws()
        {
            var item = new MaterialItem { Name = "延長線", Quantity = 3 };
            Assert.Throws<InvalidOperationException>(() =>
                StockService.Lend(item, 1, "小王", "", Now, date: Today, due: Today.AddDays(-1)));
            Assert.Equal(3, item.Quantity);
        }

        [Fact]
        public void Loan_OverdueOnlyWhileOpen()
        {
            var item = new MaterialItem { Name = "延長線", Unit = "條", Quantity = 3 };
            var lentAt = DateTime.Today.AddDays(-10);
            var (loan, _) = StockService.Lend(item, 2, "小王", "", lentAt, date: lentAt, due: DateTime.Today.AddDays(-2));

            Assert.True(loan.IsOverdue);
            Assert.Contains("已逾期 2 天", loan.Detail);

            StockService.Return(loan, item, 2, "", DateTime.Now);
            Assert.False(loan.IsOverdue);
            Assert.Equal("", loan.DueDisplay);
        }

        [Fact]
        public void Return_UsesChosenDate()
        {
            var item = new MaterialItem { Name = "延長線", Quantity = 3 };
            var (loan, _) = StockService.Lend(item, 1, "小王", "", Now, date: new DateTime(2026, 12, 1));

            var r = StockService.Return(loan, item, 1, "", Now, date: new DateTime(2026, 12, 9));

            Assert.Equal(new DateTime(2026, 12, 9, 14, 5, 0), r.Time);
            Assert.Equal(r.Time, loan.ReturnedAt);
        }
    }
}
